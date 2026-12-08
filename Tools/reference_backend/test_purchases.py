import json
from pathlib import Path
import sys
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, str(Path(__file__).parent))
from server import Repository, ProtocolError


class PurchaseProtocolTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.path = str(Path(self.temp.name) / 'purchases.sqlite')
        self.repo = Repository(self.path)
        self.login = self.repo.test_login({'gameId': 'game', 'platformId': 'wechat', 'ownerId': 'account:A'})
        self.token = self.login['token']

    def tearDown(self):
        self.repo.close(); self.temp.cleanup()

    def request(self, attempt='attempt-1', product='coins'):
        return {'intent': {'attemptId': attempt, 'ownerScope': self.login['scopeId'], 'gameId': 'game', 'platformId': 'wechat',
                           'storeId': 'reference', 'environment': 'test', 'productId': product,
                           'storeSku': self.repo.CATALOG[product][0], 'catalogVersion': 1}}

    def observed(self, attempt='attempt-1', product='coins'):
        return {'observation': self.repo.purchase_attempt(self.token, 'dispatch', self.request(attempt, product))['observation']}

    def test_exact_retry_binds_owner_and_catalog_before_charge(self):
        request = self.request()
        first = self.repo.purchase_attempt(self.token, 'dispatch', request)
        self.assertEqual(first, self.repo.purchase_attempt(self.token, 'dispatch', request))
        self.assertEqual(first, self.repo.purchase_attempt(self.token, 'query', request))
        request['intent']['productId'] = 'no_ads'; request['intent']['storeSku'] = 'test.noads.v1'
        with self.assertRaises(ProtocolError): self.repo.purchase_attempt(self.token, 'dispatch', request)

    def test_query_absent_records_terminal_rejection_so_late_dispatch_cannot_charge(self):
        rejected = self.repo.purchase_attempt(self.token, 'query', self.request())
        self.assertEqual('Rejected', rejected['status'])
        self.assertEqual(rejected, self.repo.purchase_attempt(self.token, 'dispatch', self.request()))
        self.assertEqual([], self.repo.pending_purchases(self.token)['observations'])

    def test_verified_receipt_cannot_be_forged_or_reassigned(self):
        body = self.observed()
        other = self.repo.test_login({'gameId': 'game', 'platformId': 'wechat', 'ownerId': 'account:B'})['token']
        with self.assertRaises(ProtocolError): self.repo.fulfill_purchase(other, body)
        body['observation']['receipt'] = 'forged'
        with self.assertRaises(ProtocolError): self.repo.verify_purchase(self.token, body)
        self.assertEqual(0, self.repo.read_authority(self.token)['revision'])

    def test_grant_and_dedup_survive_restart_and_confirmation_cannot_precede_grant(self):
        body = self.observed()
        with self.assertRaises(ProtocolError): self.repo.confirm_purchase(self.token, body)
        grant = self.repo.fulfill_purchase(self.token, body)
        self.repo.close(); self.repo = Repository(self.path)
        self.assertEqual(grant, self.repo.fulfill_purchase(self.token, body))
        self.assertEqual(100, json.loads(self.repo.read_authority(self.token)['snapshot'])['coins'])
        self.repo.confirm_purchase(self.token, body)
        self.assertEqual([], self.repo.pending_purchases(self.token)['observations'])
        self.assertEqual(grant, self.repo.fulfill_purchase(self.token, body))

    def test_sql_failure_rolls_back_grant_and_receipt_together(self):
        body = self.observed()
        self.repo.db.execute("CREATE TRIGGER reject_grant BEFORE INSERT ON purchase_grants BEGIN SELECT RAISE(ABORT, 'fault'); END")
        with self.assertRaises(Exception): self.repo.fulfill_purchase(self.token, body)
        self.assertEqual(0, self.repo.read_authority(self.token)['revision'])
        self.repo.db.execute('DROP TRIGGER reject_grant')
        self.assertEqual(1, self.repo.fulfill_purchase(self.token, body)['revision'])

    def test_concurrent_fulfillment_on_two_devices_grants_once(self):
        body = self.observed()
        def run(_):
            repo = Repository(self.path)
            try: return repo.fulfill_purchase(self.token, body)
            finally: repo.close()
        with ThreadPoolExecutor(max_workers=2) as pool: results = list(pool.map(run, range(2)))
        self.assertEqual(results[0], results[1]); self.assertEqual(1, self.repo.read_authority(self.token)['revision'])

    def test_consumption_and_effect_share_idempotent_transaction(self):
        self.repo.fulfill_purchase(self.token, self.observed())
        request = {'operationId': 'spend-1', 'baseRevision': 1, 'action': 'buy_life'}
        result = self.repo.spend_authority(self.token, request)
        self.assertEqual(result, self.repo.spend_authority(self.token, request))
        self.assertEqual({'coins': 90, 'lives': 1, 'entitlements': []}, json.loads(result['snapshot']))
        stale = self.repo.spend_authority(self.token, dict(request, operationId='spend-2'))
        self.assertEqual('Conflict', stale['status']); self.assertEqual(2, stale['revision'])
        with self.assertRaises(ProtocolError): self.repo.spend_authority(self.token, dict(request, baseRevision=2))

    def test_consumption_failure_cannot_lose_balance_without_business_result(self):
        self.repo.fulfill_purchase(self.token, self.observed())
        self.repo.db.execute("CREATE TRIGGER reject_operation BEFORE INSERT ON business_operations BEGIN SELECT RAISE(ABORT, 'fault'); END")
        with self.assertRaises(Exception): self.repo.spend_authority(self.token, {'operationId': 'spend-1', 'baseRevision': 1, 'action': 'buy_life'})
        self.assertEqual({'coins': 100, 'lives': 0, 'entitlements': []}, json.loads(self.repo.read_authority(self.token)['snapshot']))

    def test_entitlement_uses_logical_id_in_same_grant(self):
        grant = self.repo.fulfill_purchase(self.token, self.observed(product='no_ads'))
        self.assertEqual(['remove_ads'], json.loads(grant['snapshot'])['entitlements'])
        self.assertEqual(grant, self.repo.fulfill_purchase(self.token, self.observed(product='no_ads')))


if __name__ == '__main__': unittest.main()
