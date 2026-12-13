import importlib.util
from pathlib import Path
import unittest
import tempfile
spec = importlib.util.spec_from_file_location('contracts', Path(__file__).resolve().parents[1] / 'verify_contracts.py')
contracts = importlib.util.module_from_spec(spec); spec.loader.exec_module(contracts)
class ContractBaselineTests(unittest.TestCase):
    def test_sdk_contract_requires_active_adapter_and_defines(self):
        with tempfile.TemporaryDirectory() as tmp:
            project = Path(tmp)
            (project / 'Assets/WX-WASM-SDK-V2').mkdir(parents=True)
            with self.assertRaisesRegex(ValueError, 'WebGL'):
                contracts.require_platform_assembly(project, {})
            name = 'HCGF.Platform.WeChat'
            (project / 'Library/ScriptAssemblies').mkdir(parents=True)
            (project / 'Library/ScriptAssemblies' / (name + '.dll')).touch()
            rsp = project / (name + '.rsp')
            rsp.write_text('-define:UNITY_EDITOR')
            with self.assertRaises(ValueError):
                contracts.require_platform_assembly(project, {name: rsp})
            rsp.write_text('-define:HCGF_WECHAT_MINIGAME')
            contracts.require_platform_assembly(project, {name: rsp})

    def test_candidate_command_cannot_overwrite_frozen_contract(self):
        with self.assertRaises(ValueError):
            contracts.candidate_document({'status': 'frozen', 'api': ['A|old']}, {'A|new'}, {'A'})
        self.assertEqual(['A|new', 'B|platform'], contracts.candidate_document(
            {'status': 'pre-release candidate', 'api': ['A|old', 'B|platform']}, {'A|new'}, {'A'})['api'])
    def test_removed_signature_or_default_value_is_breaking(self):
        self.assertEqual((['A|Method|API|public void A.C.M(int n = 1)'], []), contracts.compare_api({'A|Method|API|public void A.C.M(int n = 1)'}, {'A|Method|API|public void A.C.M(int n = 2)'}))
    def test_new_required_spi_member_is_breaking_but_new_optional_interface_is_not(self):
        baseline = {'A|type|Interface|Public|A.IStore|;'}
        extra = 'A|Method|SPI|public void A.IStore.NewRequired()'
        self.assertEqual(([], [extra]), contracts.compare_api(baseline, baseline | {extra}))
        new = {'A|type|Interface|Public|A.IReadiness|;', 'A|Property|SPI|public bool A.IReadiness.Ready { get; }'}
        self.assertEqual(([], []), contracts.compare_api(baseline, baseline | new))
    def test_additive_consumer_method_does_not_break_existing_clients(self):
        baseline = {'A|type|Class|Public|A.Service|object;'}
        self.assertEqual(([], []), contracts.compare_api(baseline, baseline | {'A|Method|API|public void A.Service.NewOptional()'}))
    def test_private_setter_removal_is_not_public_contract_change(self):
        self.assertEqual(([], []), contracts.compare_api({'A|Property|API|public int A.C.Value { get; private set; }'}, {'A|Property|API|public int A.C.Value { get; }'}))
        old = 'A|Property|API|public int A.C.Value { get; set; }'
        self.assertEqual(([old], []), contracts.compare_api({old}, {'A|Property|API|public int A.C.Value { get; }'}))
    def test_concrete_optional_interface_addition_allowed_but_removal_rejected(self):
        old = 'A|type|Class|Public|A.C|object;A.IOld'
        new = 'A|type|Class|Public|A.C|object;A.IOld,A.IReadiness'
        self.assertEqual(([], []), contracts.compare_api({old}, {new}))
        self.assertEqual(([new], []), contracts.compare_api({new}, {old}))
        old_spi = old.replace('|Class|', '|Interface|')
        self.assertEqual(([old_spi], []), contracts.compare_api({old_spi}, {new.replace('|Class|', '|Interface|')}))
if __name__ == '__main__': unittest.main()
