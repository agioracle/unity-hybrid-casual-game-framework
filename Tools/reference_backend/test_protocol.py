import copy
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import urllib.error
import urllib.request

sys.path.insert(0, str(Path(__file__).parent))
from server import Repository, ProtocolError, content_id, scope_id


def content(amount=100, epoch=0):
    return {'epoch': epoch, 'entries': [{'saveKey': 'wallet', 'moduleId': 'economy', 'schemaVersion': 1, 'syncEligible': True, 'payload': json.dumps({'coins': amount}, separators=(',', ':'))}]}


class ProtocolTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.path = str(Path(self.temp.name) / 'reference.sqlite')
        self.repo = Repository(self.path)
        self.source = self.login('guest', True)
        self.target = self.login('account', False)

    def tearDown(self):
        self.repo.close(); self.temp.cleanup()

    def login(self, owner, guest=False, platform='wechat'):
        return self.repo.test_login({'gameId': 'test', 'platformId': platform, 'ownerId': owner, 'guest': guest})['token']

    def request(self, mid='migration-1'):
        data = content()
        return {'migrationId': mid, 'sourceToken': self.source, 'contentId': content_id(data), 'content': data}

    def put(self, token, version=0, operation='put-1', value=None):
        value = content() if value is None else value
        return self.repo.put_cloud(token, {'operationId': operation, 'baseVersion': version, 'contentId': content_id(value), 'content': value})

    def test_cloud_conditional_write_and_exact_retry(self):
        first = self.put(self.target)
        self.assertEqual(first, self.put(self.target))
        self.assertEqual(1, self.repo.cloud(self.target)['version'])
        self.assertEqual('Conflict', self.put(self.target, operation='other')['status'])
        with self.assertRaises(ProtocolError): self.put(self.target, version=1)
        self.assertEqual(1, self.repo.cloud(self.target)['version'])

    def test_cloud_isolated_by_platform_and_owner(self):
        self.put(self.target)
        self.assertFalse(self.repo.cloud(self.login('account', platform='douyin'))['exists'])
        self.assertFalse(self.repo.cloud(self.login('other'))['exists'])

    def test_cloud_rejects_lower_reset_epoch(self):
        self.put(self.target, value=content(epoch=2))
        self.assertEqual('Rejected', self.put(self.target, version=1, operation='old', value=content(epoch=1))['status'])
        self.assertEqual(2, self.repo.cloud(self.target)['content']['epoch'])

    def test_import_then_abort_keeps_applied_receipt_across_restart(self):
        request = self.request()
        first = self.repo.migration(self.target, 'import', request)
        self.assertEqual('Applied', first['status'])
        self.repo.close(); self.repo = Repository(self.path)
        self.assertEqual(first, self.repo.migration(self.target, 'abort', request))
        self.assertEqual(first, self.repo.migration(self.target, 'import', request))
        self.assertEqual(1, self.repo.cloud(self.target)['version'])

    def test_abort_before_import_creates_durable_tombstone(self):
        request = self.request()
        aborted = self.repo.migration(self.target, 'abort', request)
        self.repo.close(); self.repo = Repository(self.path)
        self.assertEqual('Aborted', aborted['status'])
        self.assertEqual(aborted, self.repo.migration(self.target, 'import', request))
        self.assertFalse(self.repo.cloud(self.target)['exists'])
        self.assertEqual('Applied', self.repo.migration(self.target, 'import', self.request('new-attempt'))['status'])

    def test_not_found_is_not_abort_proof(self):
        self.assertEqual('NotFound', self.repo.migration(self.target, 'query', self.request())['status'])
        self.assertEqual('Applied', self.repo.migration(self.target, 'import', self.request())['status'])

    def test_import_source_cannot_fund_two_accounts(self):
        self.repo.migration(self.target, 'import', self.request())
        other = self.login('another-account')
        with self.assertRaises(ProtocolError): self.repo.migration(other, 'import', self.request('another-id'))
        self.assertFalse(self.repo.cloud(other)['exists'])

    def test_migration_id_cannot_change_target_or_payload(self):
        self.repo.migration(self.target, 'abort', self.request())
        changed = self.request(); changed['contentId'] = content_id(content(999))
        with self.assertRaises(ProtocolError): self.repo.migration(self.target, 'import', changed)
        with self.assertRaises(ProtocolError): self.repo.migration(self.login('other'), 'import', self.request())

    def test_conflict_never_merges_or_overwrites_by_default(self):
        self.put(self.target, value=content(5))
        request = self.request()
        self.assertEqual('Conflict', self.repo.migration(self.target, 'import', request)['status'])
        self.assertEqual(content(5), self.repo.cloud(self.target)['content'])
        self.assertEqual('Aborted', self.repo.migration(self.target, 'abort', request)['status'])
        self.assertEqual(content(5), self.repo.cloud(self.target)['content'])

    def test_keep_remote_resolution_consumes_source_once(self):
        self.put(self.target, value=content(5))
        request = self.request()
        self.repo.migration(self.target, 'import', request)
        request['resolution'] = 'keep_remote'
        result = self.repo.migration(self.target, 'import', request)
        self.assertEqual('Applied', result['status'])
        self.assertEqual(content(5), result['remote']['content'])
        self.assertEqual(1, self.repo.cloud(self.target)['version'])

    def test_scope_and_source_proof_are_required(self):
        with self.assertRaises(ProtocolError): self.repo.migration(self.login('account', platform='douyin'), 'import', self.request())
        request = self.request(); request['sourceToken'] = self.target
        with self.assertRaises(ProtocolError): self.repo.migration(self.target, 'import', request)
        with self.assertRaises(ProtocolError): self.repo.cloud('invalid')

    def test_database_transaction_rolls_back_target_and_source_together(self):
        # A fault between target creation and receipt persistence must not leave partial migration.
        self.repo.db.execute("CREATE TRIGGER fail_receipt BEFORE INSERT ON migrations BEGIN SELECT RAISE(ABORT, 'injected'); END")
        with self.assertRaises(Exception): self.repo.migration(self.target, 'import', self.request())
        self.assertFalse(self.repo.cloud(self.target)['exists'])
        self.assertEqual(0, self.repo.db.execute('SELECT count(*) FROM imported_sources').fetchone()[0])
        self.repo.db.execute('DROP TRIGGER fail_receipt')
        self.assertEqual('Applied', self.repo.migration(self.target, 'import', self.request())['status'])

    def test_import_abort_compete_on_independent_connections(self):
        import threading
        for attempt in range(5):
            self.source = self.login('race-guest-' + str(attempt), True)
            target = self.login('race-target-' + str(attempt))
            request = self.request('race-' + str(attempt))
            barrier, results, errors = threading.Barrier(2), [], []
            def compete(action):
                repo = Repository(self.path)
                try:
                    barrier.wait(timeout=5)
                    results.append(repo.migration(target, action, request))
                except Exception as error:
                    errors.append(error)
                finally:
                    repo.close()
            workers = [threading.Thread(target=compete, args=(action,)) for action in ('import', 'abort')]
            for worker in workers: worker.start()
            for worker in workers: worker.join(timeout=10)
            self.assertFalse(any(worker.is_alive() for worker in workers))
            self.assertFalse(errors); self.assertEqual(2, len(results))
            self.assertEqual(results[0], results[1])
            final = self.repo.migration(target, 'query', request)
            self.assertEqual(results[0], final)
            self.assertEqual(final['status'] == 'Applied', self.repo.cloud(target)['exists'])

    def test_malformed_payload_never_creates_cloud(self):
        invalid = content(); invalid['entries'].append(copy.deepcopy(invalid['entries'][0]))
        with self.assertRaises(ProtocolError): self.put(self.target, value=invalid)
        self.assertFalse(self.repo.cloud(self.target)['exists'])


class HttpProtocolTests(unittest.TestCase):
    def test_actual_http_server_authentication_and_idempotency(self):
        with tempfile.TemporaryDirectory() as directory:
            process = subprocess.Popen([sys.executable, str(Path(__file__).with_name('server.py')), '--db', str(Path(directory) / 'http.sqlite'), '--port', '0', '--allow-test-login'], stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
            try:
                import selectors
                selector = selectors.DefaultSelector(); selector.register(process.stdout, selectors.EVENT_READ)
                self.assertTrue(selector.select(10), 'reference server did not announce readiness')
                ready = json.loads(process.stdout.readline()); selector.close()
                base = 'http://127.0.0.1:' + str(ready['address'][1])
                def call(path, body=None, token=None):
                    request = urllib.request.Request(base + path, data=None if body is None else json.dumps(body).encode(), headers={'Content-Type': 'application/json', **({'Authorization': 'Bearer ' + token} if token else {})})
                    with urllib.request.urlopen(request, timeout=5) as response: return json.load(response)
                with self.assertRaises(urllib.error.HTTPError) as context: call('/v1/cloud')
                self.assertEqual(401, context.exception.code); context.exception.close()
                login = call('/v1/test/login', {'gameId': 'test', 'platformId': 'wechat', 'ownerId': 'http-owner'})
                token = login['token']; data = content()
                request = {'operationId': 'http-1', 'baseVersion': 0, 'contentId': content_id(data), 'content': data}
                receipt = call('/v1/cloud', request, token)
                self.assertEqual(receipt, call('/v1/cloud', request, token))
                self.assertEqual(1, call('/v1/cloud', token=token)['version'])
            finally:
                process.terminate()
                try: process.wait(timeout=5)
                except subprocess.TimeoutExpired: process.kill(); process.wait(timeout=5)
                process.stdout.close(); process.stderr.close()


if __name__ == '__main__':
    unittest.main()
