#!/usr/bin/env python3
"""Local protocol reference only. Test identities are intentionally not production authentication."""
import argparse
import hashlib
import json
import secrets
import socket
import sqlite3
from contextlib import contextmanager
from http.server import BaseHTTPRequestHandler, HTTPServer


def encode(value):
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(',', ':'), allow_nan=False)


def digest(value):
    return hashlib.sha256(value.encode('utf-8')).hexdigest()


def length(value):
    # Match .NET string.Length, including supplementary characters.
    return len(value.encode('utf-16-le')) // 2


def required(value):
    if not isinstance(value, str) or not value.strip() or length(value) > 256:
        raise ProtocolError(400, 'invalid_identifier')
    return value


class ProtocolError(Exception):
    def __init__(self, status, reason):
        self.status, self.reason = status, reason


def scope_id(game, platform, owner):
    return digest(''.join(str(length(x)) + ':' + x for x in (game, platform, owner)))


def content_id(content):
    if type(content.get('epoch')) is not int or content['epoch'] < 0:
        raise ProtocolError(400, 'invalid_epoch')
    entries = content.get('entries')
    if not isinstance(entries, list):
        raise ProtocolError(400, 'invalid_entries')
    seen, parts = set(), [str(content['epoch']) + ':']
    for entry in sorted(entries, key=lambda e: e.get('saveKey', '').encode('utf-16-be')):
        for key in ('saveKey', 'moduleId'):
            required(entry.get(key))
        if entry['saveKey'] in seen or type(entry.get('schemaVersion')) is not int or entry['schemaVersion'] < 1 or not isinstance(entry.get('payload'), str):
            raise ProtocolError(400, 'invalid_entry')
        if entry.get('syncEligible', True) is not True or entry.get('resetPolicy', 0) not in (0, 1):
            raise ProtocolError(400, 'invalid_cloud_policy')
        seen.add(entry['saveKey'])
        if entry.get('syncEligible', True):
            for field in (entry['moduleId'], entry['saveKey'], str(entry['schemaVersion']), entry['payload']):
                parts.extend((str(length(field)), ':', field))
    return digest(''.join(parts))


class Repository:
    def __init__(self, path):
        self.db = sqlite3.connect(path, isolation_level=None)
        self.db.row_factory = sqlite3.Row
        self.db.execute('PRAGMA journal_mode=WAL')
        self.db.execute('PRAGMA synchronous=FULL')
        self.db.executescript('''
        CREATE TABLE IF NOT EXISTS sessions(token TEXT PRIMARY KEY, game TEXT NOT NULL, platform TEXT NOT NULL, owner TEXT NOT NULL, guest INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS cloud(scope TEXT PRIMARY KEY, version INTEGER NOT NULL, content_id TEXT NOT NULL, body TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS requests(scope TEXT NOT NULL, id TEXT NOT NULL, fingerprint TEXT NOT NULL, response TEXT NOT NULL, PRIMARY KEY(scope,id));
        CREATE TABLE IF NOT EXISTS migrations(id TEXT PRIMARY KEY, source TEXT NOT NULL, target TEXT NOT NULL, content_id TEXT NOT NULL, state TEXT NOT NULL, receipt TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS purchase_attempts(id TEXT PRIMARY KEY, owner TEXT NOT NULL, fingerprint TEXT NOT NULL, intent TEXT NOT NULL, status TEXT NOT NULL, observation TEXT, confirmed INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS purchase_grants(tx TEXT PRIMARY KEY, owner TEXT NOT NULL, receipt TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS authority(scope TEXT PRIMARY KEY, revision INTEGER NOT NULL, snapshot TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS business_operations(scope TEXT NOT NULL, id TEXT NOT NULL, fingerprint TEXT NOT NULL, receipt TEXT NOT NULL, PRIMARY KEY(scope,id));
        CREATE TABLE IF NOT EXISTS imported_sources(source TEXT PRIMARY KEY, target TEXT NOT NULL, migration_id TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS test_faults(id TEXT PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS purchase_refunds(tx TEXT PRIMARY KEY, owner TEXT NOT NULL, receipt TEXT NOT NULL);
        ''')

    def close(self):
        self.db.close()

    @contextmanager
    def transaction(self):
        self.db.execute('BEGIN IMMEDIATE')
        try:
            yield
            self.db.execute('COMMIT')
        except BaseException:
            self.db.execute('ROLLBACK')
            raise

    def test_login(self, body):
        game, platform, owner = (required(body.get(k)) for k in ('gameId', 'platformId', 'ownerId'))
        token = secrets.token_urlsafe(32)
        guest = body.get('guest') is True
        with self.transaction():
            self.db.execute('INSERT INTO sessions VALUES (?,?,?,?,?)', (digest(token), game, platform, owner, int(guest)))
        return {'token': token, 'scopeId': scope_id(game, platform, owner), 'guest': guest}

    def identity(self, token):
        if not isinstance(token, str):
            raise ProtocolError(401, 'authentication_required')
        row = self.db.execute('SELECT * FROM sessions WHERE token=?', (digest(token),)).fetchone()
        if row is None:
            raise ProtocolError(401, 'invalid_session')
        return dict(row) | {'scope': scope_id(row['game'], row['platform'], row['owner'])}

    def session(self, token, action):
        with self.transaction():
            owner = self.identity(token)
            self.db.execute('DELETE FROM sessions WHERE token=?', (digest(token),))
            if action == 'logout':
                return {'status': 'LoggedOut'}
            refreshed = secrets.token_urlsafe(32)
            self.db.execute('INSERT INTO sessions VALUES (?,?,?,?,?)',
                            (digest(refreshed), owner['game'], owner['platform'], owner['owner'], owner['guest']))
            return {'token': refreshed, 'scopeId': owner['scope'], 'guest': bool(owner['guest'])}

    def consume_test_fault(self, token, method, path, body, fault_id):
        owner = self.identity(token)
        key = digest(encode([owner['scope'], method, path, body, required(fault_id)]))
        with self.transaction():
            return self.db.execute('INSERT OR IGNORE INTO test_faults VALUES (?)', (key,)).rowcount == 1

    def cloud(self, token):
        scope = self.identity(token)['scope']
        return self._cloud(scope) | {'scopeId': scope}

    def _cloud(self, scope):
        row = self.db.execute('SELECT * FROM cloud WHERE scope=?', (scope,)).fetchone()
        if row is None:
            return {'scopeId': scope, 'exists': False, 'version': 0}
        return {'scopeId': scope, 'exists': True, 'version': row['version'], 'contentId': row['content_id'], 'content': json.loads(row['body'])}

    def put_cloud(self, token, body):
        owner = self.identity(token)
        operation = required(body.get('operationId'))
        content = body.get('content')
        if not isinstance(content, dict) or len(encode(content).encode('utf-8')) > 700 * 1024:
            raise ProtocolError(400, 'invalid_content_size')
        cid = content_id(content)
        if cid != body.get('contentId') or type(body.get('baseVersion')) is not int:
            raise ProtocolError(400, 'content_or_version_mismatch')
        fingerprint = digest(encode(body))
        with self.transaction():
            previous = self.db.execute('SELECT * FROM requests WHERE scope=? AND id=?', (owner['scope'], operation)).fetchone()
            if previous:
                if previous['fingerprint'] != fingerprint:
                    raise ProtocolError(409, 'operation_id_reused')
                return json.loads(previous['response'])
            current = self._cloud(owner['scope'])
            if current['version'] != body['baseVersion']:
                response = {'status': 'Conflict', 'current': current}
            elif current.get('content', {}).get('epoch', 0) > content['epoch']:
                response = {'status': 'Rejected', 'reason': 'stale_reset_epoch'}
            else:
                version = current['version'] + 1
                self.db.execute('INSERT OR REPLACE INTO cloud VALUES (?,?,?,?)', (owner['scope'], version, cid, encode(content)))
                response = {'status': 'Applied', 'version': version, 'contentId': cid, 'operationId': operation}
            response['scopeId'] = owner['scope']
            response['operationId'] = operation
            self.db.execute('INSERT INTO requests VALUES (?,?,?,?)', (owner['scope'], operation, fingerprint, encode(response)))
            return response

    def migration(self, token, action, body):
        target = self.identity(token)
        source = self.identity(body.get('sourceToken'))
        mid, cid = required(body.get('migrationId')), required(body.get('contentId'))
        if not source['guest'] or target['guest'] or source['scope'] == target['scope'] or (source['game'], source['platform']) != (target['game'], target['platform']):
            raise ProtocolError(403, 'invalid_migration_ownership')
        with self.transaction():
            row = self.db.execute('SELECT * FROM migrations WHERE id=?', (mid,)).fetchone()
            if row and (row['source'], row['target'], row['content_id']) != (source['scope'], target['scope'], cid):
                raise ProtocolError(409, 'migration_id_reused')
            if row and row['state'] in ('Applied', 'Aborted'):
                return json.loads(row['receipt'])
            if action == 'query':
                return json.loads(row['receipt']) if row else {'status': 'NotFound', 'migrationId': mid}
            if action == 'abort':
                receipt = {'status': 'Aborted', 'migrationId': mid, 'sourceScope': source['scope'], 'targetScope': target['scope'], 'contentId': cid}
            elif action == 'import':
                content = body.get('content')
                if not isinstance(content, dict) or len(encode(content).encode('utf-8')) > 700 * 1024 or content_id(content) != cid:
                    raise ProtocolError(400, 'migration_content_mismatch')
                consumed = self.db.execute('SELECT * FROM imported_sources WHERE source=?', (source['scope'],)).fetchone()
                if consumed and consumed['migration_id'] != mid:
                    raise ProtocolError(409, 'source_already_consumed')
                current = self._cloud(target['scope'])
                # Existing remote data is never merged or overwritten by a default import.
                if current['exists'] and body.get('resolution') != 'keep_remote':
                    receipt = {'status': 'Conflict', 'migrationId': mid, 'sourceScope': source['scope'], 'targetScope': target['scope'], 'contentId': cid, 'remote': current}
                else:
                    if not current['exists']:
                        self.db.execute('INSERT INTO cloud VALUES (?,?,?,?)', (target['scope'], 1, cid, encode(content)))
                        current = self._cloud(target['scope'])
                    self.db.execute('INSERT INTO imported_sources VALUES (?,?,?)', (source['scope'], target['scope'], mid))
                    receipt = {'status': 'Applied', 'migrationId': mid, 'sourceScope': source['scope'], 'targetScope': target['scope'], 'contentId': cid, 'remote': current}
            else:
                raise ProtocolError(404, 'unknown_migration_action')
            self.db.execute('INSERT OR REPLACE INTO migrations VALUES (?,?,?,?,?,?)', (mid, source['scope'], target['scope'], cid, receipt['status'], encode(receipt)))
            return receipt

    # Test-store catalog is backend policy, never supplied by the purchase caller.
    CATALOG = {'coins': ('test.coins.v1', 100), 'no_ads': ('test.noads.v1', 0)}

    def _account(self, token):
        owner = self.identity(token)
        if owner['guest']:
            raise ProtocolError(403, 'authenticated_owner_required')
        return owner

    def _intent(self, owner, body):
        intent = body.get('intent')
        if not isinstance(intent, dict):
            raise ProtocolError(400, 'intent_required')
        for field in ('attemptId', 'ownerScope', 'gameId', 'platformId', 'storeId', 'environment', 'productId', 'storeSku'):
            required(intent.get(field))
        expected = (owner['scope'], owner['game'], owner['platform'], 'reference', 'test')
        if tuple(intent[k] for k in ('ownerScope', 'gameId', 'platformId', 'storeId', 'environment')) != expected:
            raise ProtocolError(403, 'purchase_owner_mismatch')
        product = self.CATALOG.get(intent['productId'])
        if not product or product[0] != intent['storeSku'] or type(intent.get('catalogVersion')) is not int or intent['catalogVersion'] != 1:
            raise ProtocolError(400, 'unknown_catalog_mapping')
        return intent

    def purchase_attempt(self, token, action, body):
        owner = self._account(token); intent = self._intent(owner, body)
        aid, fingerprint = intent['attemptId'], digest(encode(intent))
        with self.transaction():
            row = self.db.execute('SELECT * FROM purchase_attempts WHERE id=?', (aid,)).fetchone()
            if row:
                if row['owner'] != owner['scope'] or row['fingerprint'] != fingerprint:
                    raise ProtocolError(409, 'attempt_id_reused')
                return {'status': row['status'], 'observation': json.loads(row['observation']) if row['observation'] else None}
            # A query for an absent intent writes a terminal rejection. A late dispatch cannot charge it afterwards.
            status = 'Observed' if action == 'dispatch' else ('Cancelled' if action == 'cancel' else 'Rejected')
            observation = {'attemptId': aid, 'transactionId': secrets.token_hex(16), 'receipt': secrets.token_urlsafe(32)} if status == 'Observed' else None
            self.db.execute('INSERT INTO purchase_attempts(id,owner,fingerprint,intent,status,observation) VALUES (?,?,?,?,?,?)',
                            (aid, owner['scope'], fingerprint, encode(intent), status, encode(observation) if observation else None))
            return {'status': status, 'observation': observation}

    def pending_purchases(self, token):
        owner = self._account(token)
        return {'observations': [json.loads(r['observation']) for r in self.db.execute(
            "SELECT observation FROM purchase_attempts WHERE owner=? AND status='Observed' AND confirmed=0 ORDER BY id", (owner['scope'],))]}

    def _verified(self, owner, observation):
        if not isinstance(observation, dict):
            raise ProtocolError(400, 'observation_required')
        row = self.db.execute('SELECT * FROM purchase_attempts WHERE id=?', (required(observation.get('attemptId')),)).fetchone()
        if not row or row['owner'] != owner['scope'] or row['status'] != 'Observed' or encode(json.loads(row['observation'])) != encode(observation):
            raise ProtocolError(403, 'unverified_transaction')
        return {'intent': json.loads(row['intent']), 'transactionId': observation['transactionId'], 'verificationId': digest(row['observation'])}

    def verify_purchase(self, token, body):
        return self._verified(self._account(token), body.get('observation'))

    @staticmethod
    def _transaction_key(verified):
        i = verified['intent']
        return scope_id(i['gameId'], i['platformId'], scope_id(i['storeId'], i['environment'], verified['transactionId']))

    def _authority(self, scope):
        row = self.db.execute('SELECT * FROM authority WHERE scope=?', (scope,)).fetchone()
        return (row['revision'], json.loads(row['snapshot'])) if row else (0, {'coins': 0, 'lives': 0, 'entitlements': []})

    def fulfill_purchase(self, token, body):
        owner = self._account(token)
        with self.transaction():
            verified = self._verified(owner, body.get('observation'))
            tx = self._transaction_key(verified)
            prior = self.db.execute('SELECT * FROM purchase_grants WHERE tx=?', (tx,)).fetchone()
            if prior:
                if prior['owner'] != owner['scope']: raise ProtocolError(403, 'transaction_already_bound')
                return json.loads(prior['receipt'])
            revision, snapshot = self._authority(owner['scope'])
            product = verified['intent']['productId']
            snapshot['coins'] += self.CATALOG[product][1]
            if product == 'no_ads' and 'remove_ads' not in snapshot['entitlements']: snapshot['entitlements'].append('remove_ads')
            if snapshot['coins'] > 2**63 - 1: raise ProtocolError(409, 'balance_overflow')
            receipt = {'transactionKey': tx, 'ownerScope': owner['scope'], 'revision': revision + 1,
                       'receiptId': secrets.token_hex(16), 'snapshot': encode(snapshot)}
            self.db.execute('INSERT OR REPLACE INTO authority VALUES (?,?,?)', (owner['scope'], revision + 1, encode(snapshot)))
            self.db.execute('INSERT INTO purchase_grants VALUES (?,?,?)', (tx, owner['scope'], encode(receipt)))
            return receipt

    def confirm_purchase(self, token, body):
        owner = self._account(token)
        with self.transaction():
            observation = body.get('observation')
            if observation is None and isinstance(body.get('transactionId'), str):
                for row in self.db.execute("SELECT observation FROM purchase_attempts WHERE owner=? AND status='Observed'", (owner['scope'],)):
                    candidate = json.loads(row['observation'])
                    if candidate['transactionId'] == body['transactionId']:
                        observation = candidate; break
            verified = self._verified(owner, observation)
            # The reference channel exercises authoritative fulfillment, so it can check the durable server grant.
            if not self.db.execute('SELECT 1 FROM purchase_grants WHERE tx=? AND owner=?', (self._transaction_key(verified), owner['scope'])).fetchone():
                raise ProtocolError(409, 'grant_required_before_confirm')
            self.db.execute('UPDATE purchase_attempts SET confirmed=1 WHERE id=?', (verified['intent']['attemptId'],))
            return {'status': 'Confirmed'}

    def read_authority(self, token):
        owner = self._account(token); revision, snapshot = self._authority(owner['scope'])
        return {'ownerScope': owner['scope'], 'revision': revision, 'snapshot': encode(snapshot)}

    def test_revoke_entitlement(self, token, body):
        owner = self._account(token)
        if body.get('entitlementId') != 'remove_ads': raise ProtocolError(400, 'unsupported_test_revocation')
        with self.transaction():
            revision, snapshot = self._authority(owner['scope'])
            if 'remove_ads' in snapshot['entitlements']:
                snapshot['entitlements'].remove('remove_ads'); revision += 1
                self.db.execute('INSERT OR REPLACE INTO authority VALUES (?,?,?)', (owner['scope'], revision, encode(snapshot)))
            return {'ownerScope': owner['scope'], 'revision': revision, 'snapshot': encode(snapshot)}

    def test_refund(self, token, body):
        owner = self._account(token)
        with self.transaction():
            verified = self._verified(owner, body.get('observation'))
            if verified['intent']['productId'] != 'no_ads':
                raise ProtocolError(400, 'test_refund_requires_nonconsumable')
            tx = self._transaction_key(verified)
            previous = self.db.execute('SELECT receipt FROM purchase_refunds WHERE tx=?', (tx,)).fetchone()
            if previous:
                return json.loads(previous['receipt'])
            if not self.db.execute('SELECT 1 FROM purchase_grants WHERE tx=?', (tx,)).fetchone():
                raise ProtocolError(409, 'grant_required_before_refund')
            # A refund removes only this order's entitlement contribution. Another paid order remains valid.
            still_owned = False
            for row in self.db.execute("SELECT observation FROM purchase_attempts WHERE owner=? AND status='Observed'", (owner['scope'],)):
                candidate = self._verified(owner, json.loads(row['observation']))
                other = self._transaction_key(candidate)
                if other != tx and candidate['intent']['productId'] == 'no_ads' and self.db.execute(
                    'SELECT 1 FROM purchase_grants WHERE tx=? AND tx NOT IN (SELECT tx FROM purchase_refunds)', (other,)).fetchone():
                    still_owned = True
            revision, snapshot = self._authority(owner['scope'])
            if not still_owned and 'remove_ads' in snapshot['entitlements']:
                snapshot['entitlements'].remove('remove_ads')
            revision += 1
            receipt = {'ownerScope': owner['scope'], 'revision': revision, 'snapshot': encode(snapshot)}
            self.db.execute('INSERT OR REPLACE INTO authority VALUES (?,?,?)', (owner['scope'], revision, encode(snapshot)))
            self.db.execute('INSERT INTO purchase_refunds VALUES (?,?,?)', (tx, owner['scope'], encode(receipt)))
            return receipt

    def spend_authority(self, token, body):
        owner = self._account(token); operation = required(body.get('operationId'))
        if body.get('action') != 'buy_life' or type(body.get('baseRevision')) is not int: raise ProtocolError(400, 'invalid_action')
        fingerprint = digest(encode(body))
        with self.transaction():
            old = self.db.execute('SELECT * FROM business_operations WHERE scope=? AND id=?', (owner['scope'], operation)).fetchone()
            if old:
                if old['fingerprint'] != fingerprint: raise ProtocolError(409, 'operation_id_reused')
                return json.loads(old['receipt'])
            revision, snapshot = self._authority(owner['scope'])
            status = 'Conflict' if body['baseRevision'] != revision else ('Rejected' if snapshot['coins'] < 10 else 'Applied')
            if status == 'Applied':
                snapshot['coins'] -= 10; snapshot['lives'] += 1; revision += 1
                self.db.execute('INSERT OR REPLACE INTO authority VALUES (?,?,?)', (owner['scope'], revision, encode(snapshot)))
            receipt = {'status': status, 'operationId': operation, 'ownerScope': owner['scope'], 'revision': revision, 'snapshot': encode(snapshot)}
            self.db.execute('INSERT INTO business_operations VALUES (?,?,?,?)', (owner['scope'], operation, fingerprint, encode(receipt)))
            return receipt


def handler(repository, allow_test_login, allow_test_faults=False):
    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *_):
            pass  # Never log bearer tokens, request bodies or identity values.

        def do_GET(self):
            self.respond('GET')

        def do_POST(self):
            self.respond('POST')

        def respond(self, method):
            try:
                size = int(self.headers.get('Content-Length', '0'))
                if size < 0 or size > 1024 * 1024:
                    raise ProtocolError(413, 'request_too_large')
                body = json.loads(self.rfile.read(size)) if size else {}
                if not isinstance(body, dict):
                    raise ProtocolError(400, 'object_required')
                auth = self.headers.get('Authorization', '')
                token = auth[7:] if auth.startswith('Bearer ') else None
                fault = self.headers.get('X-HCGF-Test-Fault')
                inject = False
                if fault:
                    if not allow_test_faults:
                        raise ProtocolError(403, 'test_faults_disabled')
                    if method != 'POST' or self.path not in ('/v1/cloud', '/v1/migration/import', '/v1/migration/abort',
                        '/v1/test/purchases/dispatch', '/v1/purchases/fulfill', '/v1/purchases/confirm', '/v1/authority/spend', '/v1/test/purchases/refund'):
                        raise ProtocolError(400, 'unsupported_fault_target')
                    if fault not in ('fail-before-commit', 'drop-after-commit'):
                        raise ProtocolError(400, 'unsupported_test_fault')
                    inject = repository.consume_test_fault(token, method, self.path, body, self.headers.get('X-HCGF-Test-Fault-Id'))
                    if inject and fault == 'fail-before-commit':
                        raise ProtocolError(503, 'injected_before_commit')
                if self.path == '/v1/test/login' and method == 'POST' and allow_test_login:
                    response = repository.test_login(body)
                elif self.path in ('/v1/session/refresh', '/v1/session/logout') and method == 'POST':
                    response = repository.session(token, self.path.rsplit('/', 1)[1])
                elif self.path in ('/v1/test/purchases/dispatch', '/v1/test/purchases/query', '/v1/test/purchases/cancel') and method == 'POST' and allow_test_login:
                    response = repository.purchase_attempt(token, self.path.rsplit('/', 1)[1], body)
                elif self.path == '/v1/test/purchases/refund' and method == 'POST' and allow_test_login:
                    response = repository.test_refund(token, body)
                elif self.path == '/v1/purchases/pending' and method == 'GET':
                    response = repository.pending_purchases(token)
                elif self.path == '/v1/purchases/verify' and method == 'POST':
                    response = repository.verify_purchase(token, body)
                elif self.path == '/v1/purchases/fulfill' and method == 'POST':
                    response = repository.fulfill_purchase(token, body)
                elif self.path == '/v1/purchases/confirm' and method == 'POST':
                    response = repository.confirm_purchase(token, body)
                elif self.path == '/v1/test/authority/revoke' and method == 'POST' and allow_test_login:
                    response = repository.test_revoke_entitlement(token, body)
                elif self.path == '/v1/authority' and method == 'GET':
                    response = repository.read_authority(token)
                elif self.path == '/v1/authority/spend' and method == 'POST':
                    response = repository.spend_authority(token, body)
                elif self.path == '/v1/cloud' and method == 'GET':
                    response = repository.cloud(token)
                elif self.path == '/v1/cloud' and method == 'POST':
                    response = repository.put_cloud(token, body)
                elif self.path in ('/v1/migration/import', '/v1/migration/abort', '/v1/migration/query') and method == 'POST':
                    response = repository.migration(token, self.path.rsplit('/', 1)[1], body)
                else:
                    raise ProtocolError(404, 'not_found')
                status = 200
                if inject and fault == 'drop-after-commit':
                    self.close_connection = True
                    self.connection.shutdown(socket.SHUT_RDWR)
                    self.connection.close()
                    return  # Genuine lost HTTP response, after the repository transaction committed.
            except ProtocolError as error:
                status, response = error.status, {'error': error.reason}
            except (ValueError, TypeError, KeyError, AttributeError):
                status, response = 400, {'error': 'malformed_request'}
            except Exception:
                status, response = 500, {'error': 'server_error'}
            payload = encode(response).encode('utf-8')
            self.send_response(status)
            self.send_header('Content-Type', 'application/json; charset=utf-8')
            self.send_header('Content-Length', str(len(payload)))
            self.end_headers()
            try:
                self.wfile.write(payload)
            except (BrokenPipeError, ConnectionResetError):
                pass
    return Handler


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--db', required=True)
    parser.add_argument('--port', type=int, default=8765)
    parser.add_argument('--allow-test-login', action='store_true')
    parser.add_argument('--allow-test-faults', action='store_true')
    args = parser.parse_args()
    repository = Repository(args.db)
    # Never expose the test identity issuer on an external network interface.
    server = HTTPServer(('127.0.0.1', args.port), handler(repository, args.allow_test_login, args.allow_test_faults))
    print(encode({'address': server.server_address, 'referenceOnly': True}), flush=True)
    try:
        server.serve_forever()
    finally:
        server.server_close(); repository.close()


if __name__ == '__main__':
    main()
