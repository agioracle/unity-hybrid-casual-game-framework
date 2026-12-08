"""Black-box acceptance against separate server processes and persistent SQLite, not repository calls."""
import http.client
import json
import selectors
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen

sys.path.insert(0, str(Path(__file__).parent))
from server import content_id


class HttpServiceTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.db = str(Path(self.temp.name) / 'service.sqlite')
        self.process = None
        self.start()
        self.login = self.sign_in('account:A')
        self.token = self.login['token']

    def tearDown(self):
        self.stop()
        self.temp.cleanup()

    def start(self, test_login=True, faults=True):
        command = [sys.executable, str(Path(__file__).with_name('server.py')), '--db', self.db, '--port', '0']
        if test_login: command.append('--allow-test-login')
        if faults: command.append('--allow-test-faults')
        self.process = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        with selectors.DefaultSelector() as selector:
            selector.register(self.process.stdout, selectors.EVENT_READ)
            if not selector.select(10):
                self.stop()
                self.fail('server readiness timed out')
            ready = json.loads(self.process.stdout.readline())
        self.assertEqual('127.0.0.1', ready['address'][0])
        self.url = 'http://127.0.0.1:' + str(ready['address'][1])

    def stop(self):
        if self.process:
            self.process.terminate()
            try: self.process.wait(timeout=5)
            except subprocess.TimeoutExpired: self.process.kill(); self.process.wait(timeout=5)
            self.process.stdout.close(); self.process.stderr.close()
            self.process = None

    def call(self, path, body=None, token=None, fault=None, expected=200):
        headers = {'Content-Type': 'application/json'}
        if token: headers['Authorization'] = 'Bearer ' + token
        if fault:
            headers.update({'X-HCGF-Test-Fault': fault, 'X-HCGF-Test-Fault-Id': 'fault-1'})
        request = Request(self.url + path, data=None if body is None else json.dumps(body).encode(), headers=headers)
        try:
            with urlopen(request, timeout=5) as response:
                status, result = response.status, json.load(response)
        except HTTPError as error:
            with error:
                status, result = error.code, json.load(error)
        self.assertEqual(expected, status, path)
        return result

    def lost(self, path, body):
        with self.assertRaises((http.client.RemoteDisconnected, ConnectionResetError, URLError)):
            self.call(path, body, self.token, 'drop-after-commit')

    def sign_in(self, owner, platform='wechat', guest=False):
        return self.call('/v1/test/login', {'gameId': 'http-test', 'platformId': platform, 'ownerId': owner, 'guest': guest})

    def intent(self, attempt='attempt-1', product='coins'):
        return {'intent': {'attemptId': attempt, 'ownerScope': self.login['scopeId'], 'gameId': 'http-test',
            'platformId': 'wechat', 'storeId': 'reference', 'environment': 'test', 'productId': product,
            'storeSku': {'coins': 'test.coins.v1', 'no_ads': 'test.noads.v1'}[product], 'catalogVersion': 1}}

    def observe(self, attempt='attempt-1', product='coins'):
        return {'observation': self.call('/v1/test/purchases/dispatch', self.intent(attempt, product), self.token)['observation']}

    def cloud_body(self, operation='cloud-1'):
        content = {'epoch': 0, 'entries': [{'moduleId': 'game', 'saveKey': 'wallet', 'schemaVersion': 1, 'payload': '{"coins":73}'}]}
        return {'operationId': operation, 'baseVersion': 0, 'contentId': content_id(content), 'content': content}

    def test_session_rotation_revocation_and_same_owner_second_device(self):
        second = self.sign_in('account:A')
        self.assertEqual(self.login['scopeId'], second['scopeId'])
        rotated = self.call('/v1/session/refresh', {}, self.token)
        self.call('/v1/cloud', token=self.token, expected=401)
        self.assertEqual(self.login['scopeId'], rotated['scopeId'])
        self.call('/v1/session/logout', {}, rotated['token'])
        self.stop(); self.start()
        self.call('/v1/cloud', token=rotated['token'], expected=401)
        self.call('/v1/cloud', token=second['token'])

    def test_cloud_drop_after_commit_restart_exact_retry_and_conflict(self):
        body = self.cloud_body()
        self.lost('/v1/cloud', body)
        self.stop(); self.start()
        self.assertEqual(1, self.call('/v1/cloud', token=self.token)['version'])
        replay = self.call('/v1/cloud', body, self.token, 'drop-after-commit')
        self.assertEqual(1, replay['version'])  # Fault marker also survives process restart.
        self.assertEqual('Conflict', self.call('/v1/cloud', self.cloud_body('other-device'), self.token)['status'])

    def test_before_commit_failure_leaves_no_charge_and_retry_charges_once(self):
        body = self.intent()
        self.call('/v1/test/purchases/dispatch', body, self.token, 'fail-before-commit', expected=503)
        self.assertEqual([], self.call('/v1/purchases/pending', token=self.token)['observations'])
        first = self.call('/v1/test/purchases/dispatch', body, self.token, 'fail-before-commit')
        self.assertEqual(first, self.call('/v1/test/purchases/dispatch', body, self.token))

    def test_dispatch_fulfill_confirm_and_spend_survive_real_lost_responses(self):
        intent = self.intent()
        self.lost('/v1/test/purchases/dispatch', intent)
        self.stop(); self.start()
        observation = self.call('/v1/test/purchases/query', intent, self.token)['observation']
        body = {'observation': observation}
        self.call('/v1/purchases/confirm', body, self.token, expected=409)
        self.lost('/v1/purchases/fulfill', body)
        self.stop(); self.start()
        receipt = self.call('/v1/purchases/fulfill', body, self.token)
        self.assertEqual(100, json.loads(receipt['snapshot'])['coins'])
        second = self.sign_in('account:A')
        self.assertEqual(receipt, self.call('/v1/purchases/fulfill', body, second['token']))
        self.lost('/v1/purchases/confirm', body)
        self.stop(); self.start()
        self.assertEqual([], self.call('/v1/purchases/pending', token=self.token)['observations'])
        self.call('/v1/purchases/confirm', body, self.token)
        spend = {'operationId': 'buy-life', 'baseRevision': 1, 'action': 'buy_life'}
        self.lost('/v1/authority/spend', spend)
        self.stop(); self.start()
        result = self.call('/v1/authority/spend', spend, self.token)
        self.assertEqual({'coins': 90, 'lives': 1, 'entitlements': []}, json.loads(result['snapshot']))
        self.assertEqual(result, self.call('/v1/authority/spend', spend, second['token']))

    def test_cancel_is_terminal_but_cannot_erase_an_observed_charge(self):
        cancelled = self.call('/v1/test/purchases/cancel', self.intent(), self.token)
        self.assertEqual('Cancelled', cancelled['status'])
        self.stop(); self.start()
        self.assertEqual(cancelled, self.call('/v1/test/purchases/dispatch', self.intent(), self.token))
        body = self.observe('paid')
        late = self.call('/v1/test/purchases/cancel', self.intent('paid'), self.token)
        self.assertEqual(body['observation'], late['observation'])
        self.assertEqual('Observed', late['status'])

    def test_forged_receipt_wrong_owner_and_platform_cannot_grant(self):
        body = self.observe()
        for owner, platform in [('account:B', 'wechat'), ('account:A', 'douyin')]:
            other = self.sign_in(owner, platform)
            self.call('/v1/purchases/fulfill', body, other['token'], expected=403)
        body['observation']['receipt'] = 'forged'
        self.call('/v1/purchases/fulfill', body, self.token, expected=403)
        self.assertEqual(0, self.call('/v1/authority', token=self.token)['revision'])

    def test_refund_restart_replay_and_repurchase_preserve_current_entitlement(self):
        body = self.observe(product='no_ads')
        old_grant = self.call('/v1/purchases/fulfill', body, self.token)
        self.lost('/v1/test/purchases/refund', body)
        self.stop(); self.start()
        refund = self.call('/v1/test/purchases/refund', body, self.token)
        self.assertEqual([], json.loads(refund['snapshot'])['entitlements'])
        self.assertEqual(old_grant, self.call('/v1/purchases/fulfill', body, self.token))
        self.assertEqual(refund, self.call('/v1/authority', token=self.token))
        fresh = self.observe('repurchase', 'no_ads')
        self.call('/v1/purchases/fulfill', fresh, self.token)
        self.assertEqual(refund, self.call('/v1/test/purchases/refund', body, self.token))
        self.assertEqual(['remove_ads'], json.loads(self.call('/v1/authority', token=self.token)['snapshot'])['entitlements'])

    def test_refunding_one_of_two_paid_orders_keeps_other_entitlement(self):
        one, two = self.observe('one', 'no_ads'), self.observe('two', 'no_ads')
        self.call('/v1/purchases/fulfill', one, self.token)
        self.call('/v1/purchases/fulfill', two, self.token)
        refund = self.call('/v1/test/purchases/refund', one, self.token)
        self.assertEqual(['remove_ads'], json.loads(refund['snapshot'])['entitlements'])
        refund = self.call('/v1/test/purchases/refund', two, self.token)
        self.assertEqual([], json.loads(refund['snapshot'])['entitlements'])

    def test_migration_lost_terminal_receipt_survives_server_restart(self):
        guest = self.sign_in('guest:A', guest=True)
        content = self.cloud_body()
        body = {'migrationId': 'migration', 'sourceToken': guest['token'], 'contentId': content['contentId'], 'content': content['content']}
        self.lost('/v1/migration/import', body)
        self.stop(); self.start()
        receipt = self.call('/v1/migration/query', body, self.token)
        self.assertEqual('Applied', receipt['status'])
        self.assertEqual(receipt, self.call('/v1/migration/abort', body, self.token))
        self.assertEqual(1, self.call('/v1/cloud', token=self.token)['version'])

    def test_test_routes_and_faults_require_explicit_flags(self):
        self.stop(); self.start(test_login=False, faults=False)
        self.call('/v1/test/login', {}, expected=404)
        self.call('/v1/test/purchases/dispatch', self.intent(), self.token, expected=404)
        self.call('/v1/cloud', self.cloud_body(), self.token, 'drop-after-commit', expected=403)
        self.assertFalse(self.call('/v1/cloud', token=self.token)['exists'])


if __name__ == '__main__':
    unittest.main()
