"""Behavioral source-invariant negatives for the selection-compatible ABI oracle."""
import unittest
import verify_selection_abi as checker

GRID = """interface IAvnGridProvider : IUnknown
{
    bool Grid_IsSupported();
    int Grid_GetRowCount();
    int Grid_GetColumnCount();
    HRESULT Grid_GetItem(int row, int column, IAvnAutomationPeer** ppv);
    IAvnAutomationPeerArray* Grid_GetVisibleCells();
    IAvnAutomationPeerArray* Grid_GetSelectedCells();
}"""
ITEM = """interface IAvnGridItemProvider : IUnknown
{
    bool GridItem_IsSupported();
    int GridItem_GetRow();
    int GridItem_GetColumn();
    int GridItem_GetRowSpan();
    int GridItem_GetColumnSpan();
    HRESULT GridItem_GetContainingGrid(IAvnAutomationPeer** ppv);
}"""
PRESS = """- (BOOL)accessibilityPerformPress
{
    if (_peer->IsInvokeProvider())
    {
        _peer->InvokeProvider_Invoke();
    }
    else if (_peer->IsExpandCollapseProvider())
    {
        _peer->ExpandCollapseProvider_Expand();
    }
    else if (_peer->IsToggleProvider())
    {
        _peer->ToggleProvider_Toggle();
    }
    return YES;
}"""


class SelectionAbiCompatibilityTests(unittest.TestCase):
    def setUp(self):
        base = ""
        for i, name in enumerate(["IAvnAutomationPeer", "IAvnAutomationPeerArray", "IAvnAutomationNode"]):
            base += "[uuid(00000000-0000-0000-0000-00000000000" + str(i) + ")]\ninterface " + name + " : IUnknown\n{\n    void Original();\n}\n"
        base += "enum AvnAutomationProperty { OriginalOne, OriginalTwo }"
        added = ""
        for iid, body in zip(checker.EXTENSIONS, [GRID, ITEM, "interface IAvnValueProviderReadOnly : IUnknown\n{\n} comment", checker.SELECTION_INTERFACE]):
            added += "\n[uuid(" + iid + ")]\n" + body
        native = "\n".join(signature + "\n{\n    return original;\n}" for signature in [
            "- (id)accessibilityParent", "- (NSArray *)accessibilityChildren",
            "- (BOOL)isAccessibilityFocused", "- (void)setAccessibilityFocused:"])
        native += "\n" + PRESS + "\n+ (NSAccessibilityElement *)acquire:\n{\nComPtr<IAvnAutomationNode> instance(peer->GetNode(), true);\nreturn dynamic_cast<AvnAutomationNode*>(instance.getRaw())->GetOwner();\n}"
        after_native = native.replace(PRESS, PRESS.replace("    return YES;", checker.PRESS_FALLBACK + "    return YES;"))
        after_native += "\n" + checker.ROLE_HELPER + "\n" + checker.QI_HELPER
        self.args = [base, base + added, native, after_native,
            'MicroComIdl Include="avn.idl"; runtimes/osx/native/libAvaloniaNative.dylib',
            'GenerateCppHeaders -derivedDataPath CreateNugetPackages RefAssemblyGenerator.GenerateRefAsmsInPackage']

    def test_exact_extension_preserves_all_original_three_controls(self):
        result = checker.validate_sources(*self.args)
        self.assertEqual(3, result['originalAbiControls'])
        self.assertTrue(result['exactOptionalSelectionExtension'])

    def rejected(self, index, before, after):
        self.assertIn(before, self.args[index])
        self.args[index] = self.args[index].replace(before, after, 1)
        with self.assertRaises(RuntimeError): checker.validate_sources(*self.args)

    def test_unknown_iid_is_rejected(self):
        self.args[1] += "\n[uuid(ffffffff-ffff-ffff-ffff-ffffffffffff)]"
        with self.assertRaisesRegex(RuntimeError, 'Unknown IID'):
            checker.validate_sources(*self.args)

    def test_base_interface_change_is_rejected(self):
        self.rejected(1, 'void Original();', 'void Original(int changed);')

    def test_reordered_original_press_dispatch_is_rejected(self):
        self.rejected(3, 'if (_peer->IsInvokeProvider())', 'if (_peer->IsToggleProvider())')

    def test_broadened_selection_roles_are_rejected(self):
        self.rejected(3, 'type == AutomationRadioButton;', 'type == AutomationRadioButton || type == AutomationListItem;')

    def test_disabled_or_optional_qi_guard_removal_is_rejected(self):
        self.rejected(3, 'IsRadioSelectionItem(peer) && peer->IsEnabled()', 'IsRadioSelectionItem(peer)')

    def test_extra_selection_method_is_rejected(self):
        self.rejected(1, 'bool SelectionItem_Select();', 'bool SelectionItem_Select();\n    void Additional();')

    def test_cached_native_owner_contract_is_retained(self):
        self.rejected(3, 'GetOwner()', 'GetDifferentOwner()')

    def test_shared_idl_build_contract_is_retained(self):
        self.rejected(5, 'GenerateCppHeaders', 'DifferentGenerator')


if __name__ == '__main__':
    unittest.main()
