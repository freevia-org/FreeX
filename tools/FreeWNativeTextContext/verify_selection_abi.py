#!/usr/bin/env python3
"""Client ABI compatibility checks for the reviewed optional selection-action extension.

Preserves the original three vendor checks while allowing only the intentional new
QI interface and Press fallback. Runtime behavior is verified separately.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import uuid

BASE = "a8dd6417fd8918570edefdbecd92d16ac7620069"
SELECTION_IID = "319e5807-824b-4c27-a589-898989898989"
EXTENSIONS = ("87ca38f6-8d57-4d9d-8f3a-3a3a3a3a3a3a", "1d9cf441-9b2f-4844-a2a6-a6a6a6a6a6a6",
              "4a189bce-02a3-4d1c-9b6c-6c6c6c6c6c6c", SELECTION_IID)
SELECTION_INTERFACE = """interface IAvnSelectionItemActions : IUnknown
{
    bool SelectionItem_Select();
}"""
PRESS_FALLBACK = """    else
    {
        auto actions = GetSelectionItemActions(_peer);
        return actions != nullptr && actions->SelectionItem_Select();
    }
"""
ROLE_HELPER = """static bool IsRadioSelectionItem(IAvnAutomationPeer* peer)
{
    if (peer == nullptr || !peer->IsSelectionItemProvider())
        return false;
    auto type = peer->GetAutomationControlType();
    return type == AutomationTabItem || type == AutomationRadioButton;
}"""
QI_HELPER = """static ComPtr<IAvnSelectionItemActions> GetSelectionItemActions(IAvnAutomationPeer* peer)
{
    ComPtr<IAvnSelectionItemActions> actions;
    if (IsRadioSelectionItem(peer) && peer->IsEnabled() &&
        peer->QueryInterface(&IID_IAvnSelectionItemActions,
            reinterpret_cast<void**>(actions.getPPV())) == S_OK)
        return actions;
    return nullptr;
}"""


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def interface(text, name):
    match = re.search(r"interface " + name + r" : IUnknown\s*\{.*?\n\}", text, re.S)
    require(match is not None, "Missing interface " + name)
    return match.group()


def method(text, signature):
    start = text.index(signature)
    opening = text.index("{", start)
    depth = 1
    for index in range(opening + 1, len(text)):
        depth += (text[index] == "{") - (text[index] == "}")
        if depth == 0:
            return text[start:index + 1]
    raise RuntimeError("Unterminated method " + signature)


def validate_sources(before_idl, after_idl, before_native, after_native, project, build):
    for name in ("IAvnAutomationPeer", "IAvnAutomationPeerArray", "IAvnAutomationNode"):
        require(interface(before_idl, name) == interface(after_idl, name), "Original base interface changed: " + name)
    def members(text):
        value = re.search(r"enum AvnAutomationProperty\s*\{(.*?)\}", text, re.S).group(1)
        value = re.sub(r"//[^\n]*", "", value)
        return [item.strip() for item in value.split(",") if item.strip()]
    old_members = members(before_idl)
    require(old_members == members(after_idl)[:len(old_members)], "Original property ordinals changed")
    old_guids = re.findall(r"\[uuid\((.*?)\)\]", before_idl)
    guids = re.findall(r"\[uuid\((.*?)\)\]", after_idl)
    require(len(set(EXTENSIONS)) == 4, "Extension IID collision")
    for value in EXTENSIONS:
        require(value not in old_guids and guids.count(value) == 1, "Missing/duplicate extension IID")
        raw = uuid.UUID(value).bytes
        require(raw[10:] == bytes([raw[9]]) * 6, "Pinned legacy native emitter IID contract changed")
    require(old_guids == [value for value in guids if value not in EXTENSIONS], "Unknown IID or original IID order changed")
    for name, digest in {"IAvnGridProvider": "110ab8f7beff03b5d94533ef51a6d1451ed1de83b785c9bc1525bdee5c1b3e89",
                         "IAvnGridItemProvider": "997f2fe47fbc98421c41630397a3f10ffec0c313ed9fcb530f64850bd1339e2e"}.items():
        require(hashlib.sha256(interface(after_idl, name).encode()).hexdigest() == digest, "Original Grid interface changed")
    require(interface(after_idl, "IAvnSelectionItemActions") == SELECTION_INTERFACE, "Selection method contract changed")
    require("[uuid(" + SELECTION_IID + ")]\n" + SELECTION_INTERFACE in after_idl, "Selection IID is not bound to exact optional interface")
    for signature in ("- (id)accessibilityParent", "- (NSArray *)accessibilityChildren",
                      "- (BOOL)isAccessibilityFocused", "- (void)setAccessibilityFocused:"):
        require(method(before_native, signature) == method(after_native, signature), "Identity/parent/children/focus behavior changed")
    signature = "- (BOOL)accessibilityPerformPress"
    old_press = method(before_native, signature)
    require(old_press.count("    return YES;") == 1, "Unexpected upstream Press structure")
    expected_press = old_press.replace("    return YES;", PRESS_FALLBACK + "    return YES;")
    require(method(after_native, signature) == expected_press, "Original Press precedence/prefix or selection fallback changed")
    require(method(after_native, "static bool IsRadioSelectionItem(") == ROLE_HELPER, "Selection role guard broadened or changed")
    require(method(after_native, "static ComPtr<IAvnSelectionItemActions> GetSelectionItemActions(") == QI_HELPER,
            "Live enabled/provider/optional-QI guard changed")
    acquire = method(after_native, "+ (NSAccessibilityElement *)acquire:")
    require("ComPtr<IAvnAutomationNode> instance(peer->GetNode(), true)" in acquire and
            "dynamic_cast<AvnAutomationNode*>(instance.getRaw())->GetOwner()" in acquire, "Cached native ownership changed")
    require("- (NSArray*)accessibilityRows" not in after_native and "- (NSArray*)accessibilityColumns" not in after_native,
            "Unexpected native grid selectors")
    for value, text in [('MicroComIdl Include="avn.idl"', project), ('runtimes/osx/native/libAvaloniaNative.dylib', project),
                        ('GenerateCppHeaders', build), ('-derivedDataPath', build), ('CreateNugetPackages', build),
                        ('RefAssemblyGenerator.GenerateRefAsmsInPackage', build)]:
        require(value in text, "Shared IDL/project/package/NUKE contract changed")
    return dict(originalAbiControls=3, originalBaseInterfacesAndPropertyOrdinals=True,
                originalIdentityOwnershipAndPressPrecedence=True, sharedIdlProjectPackageAndNukeRules=True,
                exactOptionalSelectionExtension=True, passed=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--source-git", type=Path, required=True)
    parser.add_argument("--report", type=Path, required=True)
    args = parser.parse_args()
    def old(path):
        return subprocess.check_output(["git", "--git-dir", str(args.source_git), "show", BASE + ":" + path], text=True, timeout=60)
    def new(path):
        return (args.source / path).read_text(encoding="utf-8-sig")
    idl = "src/Avalonia.Native/avn.idl"
    native = "native/Avalonia.Native/src/OSX/automation.mm"
    result = validate_sources(old(idl), new(idl), old(native), new(native),
                              new("src/Avalonia.Native/Avalonia.Native.csproj"), new("nukebuild/Build.cs"))
    args.report.write_text(json.dumps(result, indent=2) + "\n")
    print(json.dumps(result))


if __name__ == "__main__":
    main()
