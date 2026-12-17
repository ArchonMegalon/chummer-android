import json
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
MORE_PAGE = ROOT / "src/Chummer.Android/Native/MorePage.cs"
PHONE_SHELL_PAGES = ROOT / "src/Chummer.Android/Native/PhoneShellPages.cs"
APPLICATION_SETTINGS = ROOT / "src/Chummer.Android/Native/ApplicationSettingsPage.cs"
NATIVE_DIALOG = ROOT / "src/Chummer.Android/Native/NativeDialogPage.cs"
PHONE_CAPABILITIES = (
    ROOT / "docs/ANDROID_CHARACTER_SETTINGS_PHONE_CAPABILITIES.generated.json"
)
EDITABILITY_INVENTORY = (
    ROOT / "docs/ANDROID_CHUMMER5_EDITABILITY_INVENTORY.generated.json"
)
RUNTIME_CAPABILITIES = (
    ROOT
    / "src/Chummer.Android/Native/AndroidCharacterSettingsPhoneCapabilities.Generated.cs"
)


def test_new_runner_progress_wraps_and_switch_off_state_is_visible() -> None:
    dialog = NATIVE_DIALOG.read_text(encoding="utf-8")
    theme = (ROOT / "src/Chummer.Android/Native/NativeTheme.cs").read_text(encoding="utf-8")
    assert "Grid busy = new()" in dialog
    assert "new(GridLength.Auto), new(GridLength.Star)" in dialog
    assert "busy.Add(_busyLabel, 1)" in dialog
    assert "button.LineBreakMode = LineBreakMode.WordWrap" in dialog
    assert "button.MinimumHeightRequest = 50" in dialog
    assert "Switch toggle = NativeTheme.ReadableSwitch()" in dialog
    palette = (NATIVE_DIALOG.parent / "NativeTheme.Colors.cs").read_text(encoding="utf-8")
    assert 'Muted = Color.FromArgb("#61706E")' in theme
    assert 'DarkMuted = Color.FromArgb("#B0C3BC")' in palette
    assert "view.TrackTintList" in theme
    assert "RequestedTheme == AppTheme.Dark ? DarkMuted : Muted" in theme
    assert "toggle.HandlerChanged += (_, _) => ApplyContrast()" in theme
    assert "NewRunnerDialogStrings.FixedSettingsDescription" in dialog


def test_phone_more_exposes_only_the_phone_owned_settings_surface() -> None:
    more_source = MORE_PAGE.read_text(encoding="utf-8")
    phone_source = PHONE_SHELL_PAGES.read_text(encoding="utf-8")

    assert "new ApplicationSettingsPage(Coordinator)" in more_source
    assert 'automationId: "more-application-settings"' in more_source
    assert 'AutomationId = "more-updates-play-managed"' in more_source
    assert 'AutomationId = "more-check-play-updates"' in more_source
    assert "Coordinator.CheckForUpdatesAsync()" in more_source
    assert "showUnrestrictedActions: false" in phone_source


def test_internal_diagnostics_default_has_visible_control_and_explicit_build_scope() -> None:
    import xml.etree.ElementTree as ET

    policy = ET.parse(ROOT / "eng/AndroidDistribution.props").getroot()
    channel = policy.find("./PropertyGroup/ChummerDistributionChannel")
    assert channel is not None and channel.text == "development"
    symbol = policy.find("./PropertyGroup/DefineConstants")
    assert symbol is not None and symbol.attrib["Condition"] == "'$(ChummerDistributionChannel)' == 'internal'"
    assert "CHUMMER_INTERNAL_TEST" in symbol.text
    settings = APPLICATION_SETTINGS.read_text(encoding="utf-8")
    home = (ROOT / "src/Chummer.Android/Native/HomePage.cs").read_text(encoding="utf-8")
    assert "home-diagnostics-settings" not in home
    assert "AddDiagnosticNotice" not in home
    assert "SettingsDiagnostics" not in home
    assert "NativeProblemPolicy.InternalTestBuild" in settings
    assert '"SettingsDiagnosticsInternalDefault"' in settings
    assert '"SettingsDiagnosticsOtherDefault"' in settings
    for locale in ("", ".de", ".es"):
        resources = ET.parse(ROOT / f"src/Chummer.Android/Resources/Localization/PhoneStrings{locale}.resx").getroot()
        for key in ("SettingsDiagnosticsAutomatic", "SettingsDiagnosticsSwitchDetail", "SettingsDiagnosticsInternalDefault", "SettingsDiagnosticsOtherDefault"):
            assert resources.find(f"./data[@name='{key}']/value").text


def test_diagnostics_use_a_readable_switch_without_rewriting_loaded_consent() -> None:
    settings = APPLICATION_SETTINGS.read_text(encoding="utf-8")
    assert "private readonly Switch? _automaticDiagnostics;" in settings
    assert "_automaticDiagnostics = NativeTheme.ReadableSwitch();" in settings
    assert '_automaticDiagnostics.AutomationId = "settings-diagnostics-automatic"' in settings
    assert "_automaticDiagnostics.Toggled +=" in settings
    assert "if (_diagnosticsBusy || !_automaticDiagnostics.IsEnabled) return;" in settings
    assert "await RefreshDiagnosticsAsync(args.Value);" in settings
    assert "_automaticDiagnostics.Clicked" not in settings
    toggle_handler = settings.split("_automaticDiagnostics.Toggled +=", 1)[1].split("};", 1)[0]
    assert "!_diagnosticsEnabled" not in toggle_handler
    assert "_diagnosticsEnabled = await _reports.IsEnabledAsync()" in settings
    assert settings.count("_reports.SetEnabledAsync(") == 1
    refresh = settings[settings.index("private async Task RefreshDiagnosticsAsync"):]
    assert refresh.index("_diagnosticsBusy = true") < refresh.index("_automaticDiagnostics.IsToggled = _diagnosticsEnabled") < refresh.index("_diagnosticsBusy = false")
    assert "enabled is null || await _reports.SetEnabledAsync(enabled.Value)" in refresh
    assert "_diagnosticsRetryTarget = saved ? null : enabled" in refresh
    assert "_retryDiagnostics.IsVisible = _diagnosticsRetryTarget is not null" in refresh
    assert "if (_diagnosticsRetryTarget is bool target) await RefreshDiagnosticsAsync(target);" in settings


def test_phone_settings_do_not_render_the_legacy_character_settings_catalog() -> None:
    settings_source = APPLICATION_SETTINGS.read_text(encoding="utf-8")

    assert 'AutomationId = "application-settings-page"' in settings_source
    assert 'AutomationId = "settings-confirm-delete"' in settings_source
    # Language and regional formats are now independent, persisted phone controls.
    assert '"settings-language", PhoneStrings.Get("SettingsAppLanguage"' in settings_source
    assert '"settings-region", PhoneStrings.Get("SettingsRegionalFormats"' in settings_source
    assert "PhoneLocalePolicy.SavePreferences(Preferences.Default, new(language.Value, region.Value))" in settings_source
    assert 'AutomationId = "settings-updates-play-managed"' in settings_source
    assert "NativeDialogPage" not in settings_source
    assert "ActiveDialog" not in settings_source
    assert "CharacterSettings" not in settings_source


def test_unproven_visible_settings_are_clearly_marked_experimental() -> None:
    settings_source = APPLICATION_SETTINGS.read_text(encoding="utf-8")
    dialog_source = NATIVE_DIALOG.read_text(encoding="utf-8")
    inventory = json.loads(EDITABILITY_INVENTORY.read_text(encoding="utf-8"))
    unproven = [
        row
        for row in inventory["rows"]
        if row["legacy"]["formOrControl"]
        in {"EditGlobalSettings", "EditCharacterSettings"}
        and row["phone"]["status"] == "implemented_pending_emulator"
        and not row["completionProven"]
    ]

    assert len(unproven) == 26
    assert {row["phone"]["surface"] for row in unproven} == {
        "ApplicationSettingsPage",
        "NativeDialogPage",
    }
    assert all(row["e2e"]["phone"]["status"] == "scripted_not_executed" for row in unproven)
    assert '"settings-confirm-delete-experimental"' in settings_source
    assert "CurrentPhoneWizardScope.MarkExperimental(" in settings_source
    assert 'SemanticProperties.SetDescription(value, $"{title}. {description}")' in settings_source
    assert '"dialog-settings-experimental"' in dialog_source
    message_start = dialog_source.index("internal static string Message(")
    message_end = dialog_source.index("internal static string Title(", message_start)
    assert "CurrentPhoneWizardScope.MarkExperimental(" in dialog_source[message_start:message_end]


def test_unavailable_play_review_service_does_not_render_a_noop_control() -> None:
    settings_source = APPLICATION_SETTINGS.read_text(encoding="utf-8")
    guard = settings_source.index("if (_playReview is not null)")
    guarded_block = settings_source[
        guard : settings_source.index("Button save", guard)
    ]

    assert 'automationId: "settings-rate-on-google-play"' in guarded_block
    assert "OpenStoreListingAsync" in guarded_block


def test_character_settings_scope_preserves_profile_identity_and_fails_closed() -> None:
    dialog_source = NATIVE_DIALOG.read_text(encoding="utf-8")

    assert 'CharacterSettingsDialogId = "dialog.character_settings"' in dialog_source
    assert (
        'CustomDataFieldId = "characterSettingsControl-treCustomDataDirectories"'
        in dialog_source
    )
    assert 'ControlFieldPrefix = "characterSettingsControl-"' in dialog_source
    assert 'AutomationId = "dialog-settings-scope"' in dialog_source
    assert "AndroidCharacterSettingsPhoneCapabilities.TryGet" in dialog_source
    assert "AndroidCharacterSettingsPhoneCapabilities.SupportedSectionIds" in dialog_source
    assert "IsExpectedCapabilityField(sectionId, field, capability)" in dialog_source
    assert "matches.Length == 1 && IsExpectedSectionField(matches[0])" in dialog_source
    assert "return new NativeDialogScopedField(false" in dialog_source
    assert "Every other dialog passes through unchanged" in dialog_source


def test_visible_native_dialog_inputs_have_one_localized_accessible_label() -> None:
    dialog_source = NATIVE_DIALOG.read_text(encoding="utf-8")

    assert dialog_source.count(
        "NativeDialogAccessibility.BindFieldLabel(label,"
    ) == 5
    assert 'BindFieldLabel(label, summary, $"{scopedField.Label}. {summary.Text}")' in dialog_source
    for control in ("picker", "toggle", "editor", "entry"):
        assert f"BindFieldLabel(label, {control}, scopedField.Label)" in dialog_source
    assert "SemanticProperties.SetDescription(input, accessibleLabel)" in dialog_source
    assert "AutomationProperties.SetLabeledBy(input, decorativeLabel)" in dialog_source
    assert (
        "AutomationProperties.SetIsInAccessibleTree(decorativeLabel, false)"
        in dialog_source
    )
    assert "if (scopedField.IsVisible)" in dialog_source
    assert "body.Add(CreateField(dialog.Id, _renderGeneration, field, scopedField))" in dialog_source
    assert dialog_source.count(
        "_coordinator.UpdateDialogFieldAsync(binding.FieldId, value)"
    ) == 2


def test_character_settings_title_and_actions_use_stable_localized_ids() -> None:
    dialog_source = NATIVE_DIALOG.read_text(encoding="utf-8")

    assert "AndroidDialogSettingsScope.Title(dialog)" in dialog_source
    assert "AndroidDialogSettingsScope.ActionLabel(dialog, action)" in dialog_source
    expected = {
        "save": "CharacterSettingsActionSave",
        "save_and_close": "CharacterSettingsActionSaveAndClose",
        "save_as": "CharacterSettingsActionSaveAs",
        "rename": "CharacterSettingsActionRename",
        "delete": "CharacterSettingsActionDelete",
        "restore_defaults": "CharacterSettingsActionRestoreDefaults",
        "cancel": "CharacterSettingsActionCancel",
    }
    for action_id, resource_key in expected.items():
        assert f'["{action_id}"] = ("{resource_key}"' in dialog_source
    assert 'PhoneStrings.Get("CharacterSettingsTitle", "Character Settings", culture)' in dialog_source


def test_character_settings_phone_capability_inventory_is_exhaustive_and_fail_closed() -> None:
    inventory = json.loads(PHONE_CAPABILITIES.read_text(encoding="utf-8"))
    controls = inventory["controls"]
    visible = [row for row in controls if row["phoneStatus"] == "visible_editable"]
    hidden = [row for row in controls if row["phoneStatus"] == "hidden_preserved"]

    assert inventory["scope"] == "current_phone_wizard_only"
    assert inventory["summary"] == {
        "valueControlCount": 150,
        "visibleEditableCount": 17,
        "hiddenPreservedCount": 133,
        "visibleSectionCount": 5,
    }
    assert len({row["fieldId"] for row in controls}) == 150
    assert {row["sectionId"] for row in visible} == {
        "ware",
        "rules",
        "karma",
        "limits",
        "build",
    }
    assert all(row["androidBehavior"] and row["behaviorEvidence"] for row in visible)
    assert all(row["labelResourceKey"] and row["englishLabel"] for row in visible)
    assert all(row["androidBehavior"] is None for row in hidden)
    assert all("unchanged" in row["rationale"] for row in hidden)

    by_control = {row["legacyControl"]: row for row in controls}
    for desktop_or_unwired in (
        "treSourcebook",
        "treCustomDataDirectories",
        "chkIgnoreArt",
        "nudKarmaSpecialization",
        "txtNuyenExpression",
        "nudMaxSkillRatingCreate",
        "nudStartingKarma",
        "nudMaxAvail",
    ):
        assert by_control[desktop_or_unwired]["phoneStatus"] == "hidden_preserved"

    runtime_source = RUNTIME_CAPABILITIES.read_text(encoding="utf-8")
    for row in visible:
        assert f'new("{row["legacyControl"]}", "{row["fieldId"]}"' in runtime_source
    for row in hidden:
        assert f'new("{row["legacyControl"]}", "{row["fieldId"]}"' not in runtime_source
