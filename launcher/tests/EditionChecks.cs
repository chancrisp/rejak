#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using ReJak.Launcher;

namespace ReJak.Launcher.Tests;

internal static class EditionChecks
{
    private sealed class CheckFailureException(string message) : Exception(message);

    // Valid Jak 1 pc-settings.gc top-level keys from goal_src/jak1/pc/pckernel-common.gc and pckernel.gc.
    // OpenGOAL's dosettings parser aborts the entire settings file if any unrecognized key is present.
    private static readonly HashSet<string> KnownJak1SettingsKeys = new(StringComparer.Ordinal)
    {
        "fps",
        "camera-distance",
        "color-saturation",
        "window-size",
        "smooth-movement?",
        "game-size",
        "msaa",
        "aspect-state",
        "display-mode",
        "monitor",
        "letterbox",
        "vsync",
        "font-scale",
        "audio-latency-ms",
        "audio-pan-override",
        "audio-volume-override",
        "audio-channel-nb",
        "gfx-renderer",
        "gfx-resolution",
        "gfx-anisotropy",
        "shrub-dist-mod",
        "lod-dist-mod",
        "lod-force-tfrag",
        "lod-force-tie",
        "lod-force-ocean",
        "lod-force-actor",
        "game-language",
        "subtitle-speaker",
        "territory",
        "ignore-controller-win-unfocused?",
        "controller-hp-led?",
        "controller-eco-led?",
        "controller-heat-led?",
        "stick-deadzone",
        "keyboard-enabled?",
        "mouse-enabled?",
        "mouse-camera?",
        "mouse-xsens",
        "mouse-ysens",
        "mouse-movement?",
        "auto-hide-cursor?",
        "ps2-read-speed?",
        "ps2-parts?",
        "ps2-music?",
        "ps2-se?",
        "ps2-hints?",
        "ps2-shadow?",
        "ps2-lod-dist?",
        "force-envmap?",
        "force-actors?",
        "music-fade?",
        "use-vis?",
        "hinttitles?",
        "discord-rpc?",
        "speedrunner-mode?",
        "cutscene-skips?",
        "first-camera-h-inverted?",
        "first-camera-v-inverted?",
        "third-camera-h-inverted?",
        "third-camera-v-inverted?",
        "music-fadein?",
        "music-fadeout?",
        "controller-led-brightness",
        "controller-led-min-brightness",
        "controller-led-max-brightness",
        "memcard-volume-sfx",
        "memcard-volume-music",
        "memcard-volume-dialog",
        "memcard-vibration?",
        "debug-font-scale",
        "debug-font-scale-auto?",
        "panic",
        // Jak 1 specific (pckernel.gc)
        "money-starburst?",
        "extra-hud?",
        "skip-movies?",
        "subtitles?",
        "subtitle-language",
        "text-language",
        "scenes-seen",
        "memcard-play-hints?",
        "secrets",
    };

    private static readonly string[] ManagedKeys =
    [
        "fps",
        "msaa",
        "stick-deadzone",
        "subtitles?",
        "third-camera-h-inverted?",
        "vsync",
    ];

    private static readonly Regex GoalFloatRegex = new(@"^-?[0-9]+(\.[0-9]+)?$", RegexOptions.CultureInvariant);

    public static int Main(string[] args)
    {
        string repoRoot = FindRepoRoot();
        string outDir = Path.Combine(repoRoot, "out");
        Directory.CreateDirectory(outDir);

        string tempBase = Path.Combine(
            outDir,
            $"edition-checks-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempBase);

        var tests = new (string Name, Action<string> Body)[]
        {
            ("ProfilePaths_AbsoluteDistinctAndReadOnly", TestProfilePathsAbsoluteDistinctAndReadOnly),
            ("Reimagined_LaunchFlagsOnlyForReimagined", TestReimaginedLaunchFlags),
            ("Ps2Look_PersistsAndKeepsOwnSettings", TestPs2Look),
            ("Read_ReadOnlyDefaultsAndReasonableValues", TestReadReadOnlyDefaultsAndReasonableValues),
            ("Camera_Settings", TestCameraSettings),
            ("Saturation_PerEditionAndReversible", TestSaturation),
            ("SmoothMovement_OptIn", TestSmoothMovement),
            ("SaveAndRead_RoundTripAndGoalSyntax", TestSaveAndReadRoundTripAndGoalSyntax),
            ("SaveAndRead_CultureInvariantFloatFormatting", TestCultureInvariantFloatFormatting),
            ("ProfileIsolation_SettingsSavesAndFaithfulPreservation", TestProfileIsolationAndFaithfulPreservation),
            ("UnknownSettingsPreservation_FullAndMinimalFiles", TestUnknownSettingsPreservation),
            ("InvalidSettings_RejectedWithoutCorruptingExistingFile", TestInvalidSettingsRejectedWithoutCorruption),
            ("MalformedFiles_HandledSafely", TestMalformedFilesHandledSafely),
            ("Prepare_ProcessStartInfoAndStartingSettings", TestPrepareProcessStartInfoAndStartingSettings),
            ("Prepare_ValidatesMissingRuntimeDataAndBlockedProfile", TestPrepareValidatesMissingFilesAndBlockedProfile),
            ("Prepare_RequiresRuntimeDllsWithAnyFfmpegVersion", TestPrepareRequiresRuntimeDlls),
            ("Prepare_SeedsKeyboardOnAndDiscordOff", TestPrepareSeedsKeyboardOnAndDiscordOff),
            ("Prepare_RejectsMalformedJsonBeforeWriting", TestPrepareRejectsMalformedJson),
            ("Controls_NewProfile", TestControlsNewProfile),
            ("Controls_AssignSwapAndClear", TestControlsAssignSwapAndClear),
            ("Controls_KeepTheRestOfTheFile", TestControlsKeepTheRestOfTheFile),
            ("Controls_DamagedFilesAreLeftAlone", TestControlsDamagedFiles),
            ("Controls_KeyCodes", TestControlsKeyCodes),
            ("Mouse_SettingsPerProfile", TestMouseSettings),
            ("Save_KeepsFpsAheadOfEnabledVsync", TestSaveKeepsFpsAheadOfVsync),
            ("Constructor_RelativeRootAndBlankRoot", TestRelativeRootAndBlankRoot),
            ("Debug_CheckpointsMatchTheCampaign", TestDebugCheckpointsMatchTheCampaign),
            ("Debug_TravelMenuMatchesTheLauncher", TestDebugTravelMenuMatchesTheLauncher),
            ("Debug_LaunchContractAndFirstRun", TestDebugLaunchContractAndFirstRun),
            ("Debug_LeavesEditionProfilesAlone", TestDebugLeavesEditionProfilesAlone),
            ("Debug_RejectsUnknownCheckpointsBeforeWriting", TestDebugRejectsUnknownCheckpoints),
            ("Debug_RejectsBlockedOrDamagedProfile", TestDebugRejectsBlockedOrDamagedProfile),
            ("Debug_RejectsLinksAnywhereInTheProfile", TestDebugRejectsLinks),
            ("Debug_RejectsHardLinkedSaves", TestDebugRejectsHardLinkedSaves),
        };

        int passed = 0;
        int failed = 0;
        Console.WriteLine($"ReJak EditionChecks using synthetic root base: {tempBase}");

        for (int i = 0; i < tests.Length; i++)
        {
            var (name, body) = tests[i];
            string caseDir = Path.Combine(tempBase, $"case-{i + 1:D2}-{name}");
            Directory.CreateDirectory(caseDir);
            try
            {
                body(caseDir);
                passed++;
                Console.WriteLine($"[PASS] {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"[FAIL] {name}: {ex.Message}");
                if (ex is not CheckFailureException)
                {
                    Console.WriteLine($"       Exception type: {ex.GetType().FullName}");
                }
            }
        }

        Console.WriteLine($"Summary: {passed} passed, {failed} failed (total {tests.Length}).");
        return failed == 0 ? 0 : 1;
    }

    private static void TestProfilePathsAbsoluteDistinctAndReadOnly(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        Directory.CreateDirectory(root);

        var store = new EditionStore(root);
        string faithful = store.ProfilePath(Edition.Faithful);
        string reimagined = store.ProfilePath(Edition.Reimagined);

        AssertTrue(Path.IsPathFullyQualified(faithful), $"Faithful ProfilePath must be absolute, got '{faithful}'.");
        AssertTrue(Path.IsPathFullyQualified(reimagined), $"Reimagined ProfilePath must be absolute, got '{reimagined}'.");

        string expectedFaithful = NormalizePath(Path.Combine(root, ".rejak-player"));
        string expectedReimagined = NormalizePath(Path.Combine(root, ".rejak-reimagined"));

        AssertPathsEqual(expectedFaithful, faithful, "Faithful ProfilePath");
        AssertPathsEqual(expectedReimagined, reimagined, "Reimagined ProfilePath");
        AssertTrue(!PathsEqual(faithful, reimagined), "Faithful and Reimagined profile paths must be distinct.");

        AssertTrue(!Directory.Exists(faithful) && !File.Exists(faithful),
            "ProfilePath(Faithful) must not create files or directories.");
        AssertTrue(!Directory.Exists(reimagined) && !File.Exists(reimagined),
            "ProfilePath(Reimagined) must not create files or directories.");
    }

    private static void TestReadReadOnlyDefaultsAndReasonableValues(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        Directory.CreateDirectory(root);

        var store = new EditionStore(root);
        EditionSettings faithful = store.Read(Edition.Faithful);
        EditionSettings reimagined = store.Read(Edition.Reimagined);

        // Read must remain strictly read-only when profile directories do not exist.
        AssertTrue(!Directory.Exists(store.ProfilePath(Edition.Faithful)),
            "Read(Faithful) must not create the .rejak-player directory.");
        AssertTrue(!Directory.Exists(store.ProfilePath(Edition.Reimagined)),
            "Read(Reimagined) must not create the .rejak-reimagined directory.");
        AssertTrue(Directory.GetFileSystemEntries(root).Length == 0,
            "Read() on a fresh root must not create any files or directories.");

        AssertReasonableSettings(faithful, "Faithful defaults");
        AssertReasonableSettings(reimagined, "Reimagined defaults");

        AssertEqual(120, faithful.Fps, "New Faithful profile frame rate");
        AssertEqual(1, faithful.Msaa, "Faithful default Msaa (PC_DEFAULT_MSAA is 1 = off)");
        AssertFloatNear(0.3f, faithful.Deadzone, 0.001f, "Faithful default Deadzone (stock stick-deadzone is 0.3)");
        AssertEqual(false, faithful.Subtitles, "Faithful default Subtitles (retail default is #f)");
        AssertEqual(false, faithful.InvertCameraX, "New Faithful profiles use the modern horizontal camera");
        AssertEqual(false, faithful.VSync, "New Faithful profile VSync");

        // Reimagined defaults should differ from Faithful and stay at least as enhanced.
        AssertTrue(faithful != reimagined, "Reimagined defaults should differ from Faithful defaults.");
        AssertTrue(reimagined.Msaa >= faithful.Msaa, "Reimagined default Msaa should not be lower than Faithful.");
        AssertTrue(reimagined.Fps >= faithful.Fps, "Reimagined default Fps should not be lower than Faithful.");
        AssertTrue(reimagined.Deadzone <= faithful.Deadzone + 0.001f,
            "Reimagined default Deadzone should not be looser than Faithful.");
    }

    private static void TestCameraSettings(string root)
    {
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);
        foreach (var edition in new[] { Edition.Faithful, Edition.Reimagined })
        {
            var original = store.Read(edition);
            AssertTrue(!original.InvertCameraX && original.CameraDistance == 0, "New profile camera");
            var file = SettingsFilePath(store, edition);
            store.Save(edition, original);
            var baseline = File.ReadAllText(file);
            AssertTrue(baseline.Contains("(third-camera-h-inverted? #f)") &&
                       !baseline.Contains("camera-distance"), "Modern X with original distance");
            foreach (int distance in new[] { 1, 2 })
            {
                var tuned = original with { CameraDistance = distance, InvertCameraX = true, SmoothMovement = true };
                store.Save(edition, tuned);
                AssertSettingsEqual(tuned, new EditionStore(root).Read(edition), "Camera reload");
                AssertTrue(File.ReadAllText(file).Contains($"(camera-distance {distance})"), "Distance token");
            }
            store.Save(edition, original);
            AssertEqual(baseline, File.ReadAllText(file), "Reverting camera and movement restores settings");
        }
    }

    private static void TestSaturation(string root)
    {
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);
        foreach (var edition in new[] { Edition.Faithful, Edition.Reimagined })
        {
            var original = store.Read(edition);
            AssertEqual(100, original.Saturation, "Unmodified colors on a new profile");
            store.Save(edition, original);
            var file = SettingsFilePath(store, edition);
            var baseline = File.ReadAllBytes(file);
            AssertTrue(!File.ReadAllText(file).Contains("color-saturation"), "No extension at 100%");
            foreach (int percent in new[] { EditionSettings.Ps2Saturation, 0, 43, 99 })
            {
                var changed = original with { Saturation = percent };
                store.Save(edition, changed);
                AssertSettingsEqual(changed, new EditionStore(root).Read(edition), "Saturation reload");
                ValidateGoalSettingsFile(file, allowUnknownKeys: false, expectedSettings: changed, requireAllManagedKeysPresent: true);
                var other = edition == Edition.Faithful ? Edition.Reimagined : Edition.Faithful;
                AssertEqual(100, store.Read(other).Saturation, "Keep edition colors independent");
            }
            store.Save(edition, original);
            AssertBytesEqual(baseline, File.ReadAllBytes(file), "Reset restores the original settings exactly");
        }
    }

    private static void TestSmoothMovement(string root)
    {
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);
        var original = store.Read(Edition.Faithful);
        AssertTrue(!original.SmoothMovement, "Stock movement is the default");
        store.Save(Edition.Faithful, original);
        var file = SettingsFilePath(store, Edition.Faithful);
        AssertTrue(!File.ReadAllText(file).Contains("smooth-movement?"), "Legacy profile remains compatible");
        var before = File.ReadAllText(file);
        var tuned = original with { SmoothMovement = true };
        store.Save(Edition.Faithful, tuned);
        ValidateGoalSettingsFile(file, allowUnknownKeys: false, expectedSettings: tuned, requireAllManagedKeysPresent: true);
        AssertSettingsEqual(tuned, new EditionStore(root).Read(Edition.Faithful), "Reload tuning");
        AssertTrue(!store.Read(Edition.Reimagined).SmoothMovement, "Independent editions");
        store.Save(Edition.Faithful, original);
        AssertSettingsEqual(original, store.Read(Edition.Faithful), "Restore original movement");
        AssertEqual(before, File.ReadAllText(file), "Toggling on and off preserves original profile");

        WriteUtf8NoBom(file, "(settings #x1000a00040000\n  (smooth-movement? #t)\n  )\n");
        store.Save(Edition.Faithful, original);
        AssertSettingsEqual(original, store.Read(Edition.Faithful), "Insert fps and remove first key together");
    }

    private static void TestSaveAndReadRoundTripAndGoalSyntax(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);

        // Values deliberately chosen so all 6 differ from stock OpenGOAL defaults.
        var customReimagined = new EditionSettings(
            Fps: 150,
            Msaa: 4,
            Deadzone: 0.15f,
            Subtitles: true,
            InvertCameraX: false,
            VSync: false);

        store.Save(Edition.Reimagined, customReimagined);

        string reimaginedFile = SettingsFilePath(store, Edition.Reimagined);
        AssertTrue(File.Exists(reimaginedFile), $"Expected pc-settings.gc at '{reimaginedFile}'.");
        ValidateGoalSettingsFile(
            reimaginedFile,
            allowUnknownKeys: false,
            expectedSettings: customReimagined,
            requireAllManagedKeysPresent: true);

        EditionSettings readBack = store.Read(Edition.Reimagined);
        AssertSettingsEqual(customReimagined, readBack, "Reimagined custom round-trip");

        // Exercise boundary valid values across multiple saves on Faithful as well.
        var edgeCases = new[]
        {
            new EditionSettings(Fps: 60, Msaa: 1, Deadzone: 0.0f, Subtitles: false, InvertCameraX: true, VSync: true),
            new EditionSettings(Fps: 120, Msaa: 1, Deadzone: 0.3f, Subtitles: false, InvertCameraX: true, VSync: false),
            new EditionSettings(Fps: 100, Msaa: 2, Deadzone: 0.25f, Subtitles: true, InvertCameraX: true, VSync: false),
            new EditionSettings(Fps: 150, Msaa: 8, Deadzone: 0.5f, Subtitles: false, InvertCameraX: false, VSync: true),
            new EditionSettings(Fps: 60, Msaa: 16, Deadzone: 1.0f, Subtitles: true, InvertCameraX: false, VSync: false),
        };

        string faithfulFile = SettingsFilePath(store, Edition.Faithful);
        foreach (EditionSettings sample in edgeCases)
        {
            store.Save(Edition.Faithful, sample);
            ValidateGoalSettingsFile(
                faithfulFile,
                allowUnknownKeys: false,
                expectedSettings: sample,
                requireAllManagedKeysPresent: false);
            EditionSettings actual = store.Read(Edition.Faithful);
            AssertSettingsEqual(sample, actual, $"Faithful edge round-trip {sample}");
        }

        // Verify no stray temp files were left behind in settings directory.
        string settingsDir = Path.GetDirectoryName(faithfulFile)!;
        string[] strayTempFiles = Directory.GetFiles(settingsDir)
            .Where(f =>
            {
                string name = Path.GetFileName(f);
                return name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                       name.EndsWith(".temp", StringComparison.OrdinalIgnoreCase) ||
                       name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase);
            })
            .ToArray();
        AssertTrue(strayTempFiles.Length == 0,
            $"Found stray temp files in '{settingsDir}': {string.Join(", ", strayTempFiles.Select(Path.GetFileName))}");
    }

    private static void TestCultureInvariantFloatFormatting(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);

        CultureInfo previousCulture = Thread.CurrentThread.CurrentCulture;
        try
        {
            // French locale uses ',' as decimal separator; GOAL's string->float only accepts '.'.
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

            var sample = new EditionSettings(
                Fps: 100,
                Msaa: 4,
                Deadzone: 0.125f,
                Subtitles: true,
                InvertCameraX: false,
                VSync: false);

            store.Save(Edition.Reimagined, sample);
            string file = SettingsFilePath(store, Edition.Reimagined);
            ValidateGoalSettingsFile(file, allowUnknownKeys: false, expectedSettings: sample, requireAllManagedKeysPresent: true);

            EditionSettings readBack = store.Read(Edition.Reimagined);
            AssertSettingsEqual(sample, readBack, "fr-FR culture round-trip");
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previousCulture;
        }
    }

    private static void TestProfileIsolationAndFaithfulPreservation(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        CreateValidSyntheticRoot(root);
        var store = new EditionStore(root);

        // Seed existing player Faithful profile (mirroring real checkout .rejak-player).
        string faithfulSettingsPath = SettingsFilePath(store, Edition.Faithful);
        Directory.CreateDirectory(Path.GetDirectoryName(faithfulSettingsPath)!);
        string existingFaithfulContent =
            "(settings #x1000A00040000\n" +
            "  (fps 150)\n" +
            "  (game-size 2560 1440)\n" +
            "  (vsync #f)\n" +
            "  (discord-rpc? #f)\n" +
            "  )\n";
        WriteUtf8NoBom(faithfulSettingsPath, existingFaithfulContent);

        // Seed distinct saves and JSON settings in both profiles.
        string faithfulSavePath = Path.Combine(
            store.ProfilePath(Edition.Faithful), "OpenGOAL", "jak1", "saves", "BASCUS-97124AYBABTU!", "bank0.bin");
        string reimaginedSavePath = Path.Combine(
            store.ProfilePath(Edition.Reimagined), "OpenGOAL", "jak1", "saves", "BASCUS-97124AYBABTU!", "bank0.bin");
        string faithfulInputJson = Path.Combine(
            store.ProfilePath(Edition.Faithful), "OpenGOAL", "jak1", "settings", "input-settings.json");
        string reimaginedDisplayJson = Path.Combine(
            store.ProfilePath(Edition.Reimagined), "OpenGOAL", "jak1", "settings", "display-settings.json");

        byte[] faithfulSaveBytes = Encoding.ASCII.GetBytes("FAITHFUL-SAVE-DATA-SLOT-0");
        byte[] reimaginedSaveBytes = Encoding.ASCII.GetBytes("REIMAGINED-SAVE-DATA-SLOT-0");
        byte[] faithfulInputBytes = Encoding.UTF8.GetBytes("{\"keyboard_enabled\": true}\n");
        byte[] reimaginedDisplayBytes = Encoding.UTF8.GetBytes("{\"display_mode\": 2}\n");

        WriteBytes(faithfulSavePath, faithfulSaveBytes);
        WriteBytes(reimaginedSavePath, reimaginedSaveBytes);
        WriteBytes(faithfulInputJson, faithfulInputBytes);
        WriteBytes(reimaginedDisplayJson, reimaginedDisplayBytes);

        byte[] originalFaithfulSettingsBytes = File.ReadAllBytes(faithfulSettingsPath);

        // Partial existing Faithful settings file should read saved keys and default missing keys.
        EditionSettings faithfulRead = store.Read(Edition.Faithful);
        AssertEqual(150, faithfulRead.Fps, "Partial Faithful read Fps");
        AssertEqual(false, faithfulRead.VSync, "Partial Faithful read VSync");
        AssertEqual(1, faithfulRead.Msaa, "Partial Faithful read missing Msaa defaults to 1");
        AssertFloatNear(0.3f, faithfulRead.Deadzone, 0.001f, "Partial Faithful read missing Deadzone defaults to 0.3");
        AssertEqual(false, faithfulRead.Subtitles, "Partial Faithful read missing Subtitles defaults to false");
        AssertEqual(true, faithfulRead.InvertCameraX, "Partial Faithful read missing InvertCameraX defaults to true");

        // Saving and preparing Reimagined must NEVER touch Faithful's settings, saves, or JSON files.
        var reimaginedSettings = new EditionSettings(100, 8, 0.12f, true, false, false);
        store.Save(Edition.Reimagined, reimaginedSettings);
        _ = store.Prepare(Edition.Reimagined);

        AssertBytesEqual(originalFaithfulSettingsBytes, File.ReadAllBytes(faithfulSettingsPath),
            "Saving/Preparing Reimagined must not modify Faithful pc-settings.gc");
        AssertBytesEqual(faithfulSaveBytes, File.ReadAllBytes(faithfulSavePath),
            "Saving/Preparing Reimagined must not modify Faithful save data");
        AssertBytesEqual(faithfulInputBytes, File.ReadAllBytes(faithfulInputJson),
            "Saving/Preparing Reimagined must not modify Faithful input-settings.json");

        string reimaginedSettingsPath = SettingsFilePath(store, Edition.Reimagined);
        byte[] savedReimaginedSettingsBytes = File.ReadAllBytes(reimaginedSettingsPath);

        // Preparing Faithful must NOT overwrite existing Faithful settings and must NOT touch Reimagined.
        _ = store.Prepare(Edition.Faithful);
        EditionSettings faithfulAfterPrepare = store.Read(Edition.Faithful);
        AssertEqual(150, faithfulAfterPrepare.Fps, "Prepare(Faithful) must preserve existing Fps");
        AssertEqual(false, faithfulAfterPrepare.VSync, "Prepare(Faithful) must preserve existing VSync");

        string faithfulTextAfterPrepare = File.ReadAllText(faithfulSettingsPath);
        AssertTrue(faithfulTextAfterPrepare.Contains("game-size", StringComparison.Ordinal) &&
                   faithfulTextAfterPrepare.Contains("2560", StringComparison.Ordinal) &&
                   faithfulTextAfterPrepare.Contains("discord-rpc?", StringComparison.Ordinal),
            "Prepare(Faithful) must preserve unmanaged settings in existing Faithful pc-settings.gc.");

        AssertBytesEqual(savedReimaginedSettingsBytes, File.ReadAllBytes(reimaginedSettingsPath),
            "Prepare(Faithful) must not modify Reimagined pc-settings.gc");
        AssertBytesEqual(reimaginedSaveBytes, File.ReadAllBytes(reimaginedSavePath),
            "Prepare(Faithful) must not modify Reimagined save data");
        AssertBytesEqual(reimaginedDisplayBytes, File.ReadAllBytes(reimaginedDisplayJson),
            "Prepare(Faithful) must not modify Reimagined display-settings.json");
    }

    private static void TestUnknownSettingsPreservation(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);

        // Case 1: Full realistic file with unmanaged multi-arg keys, nested (secrets ...), and unknown keys.
        string fullFile = SettingsFilePath(store, Edition.Reimagined);
        Directory.CreateDirectory(Path.GetDirectoryName(fullFile)!);
        string seedFull =
            "(settings #x1000a00040000\n" +
            "  (fps 60)\n" +
            "  (msaa 1)\n" +
            "  (aspect-state aspect4x3 4 3 #t)\n" +
            "  (window-size 1920 1080)\n" +
            "  (game-size 2560 1440)\n" +
            "  (vsync #t)\n" +
            "  (stick-deadzone 0.3000)\n" +
            "  (discord-rpc? #f)\n" +
            "  (first-camera-h-inverted? #f)\n" +
            "  (third-camera-h-inverted? #t)\n" +
            "  (third-camera-v-inverted? #t)\n" +
            "  (hinttitles? #t)\n" +
            "  (subtitle-speaker auto)\n" +
            "  (memcard-volume-sfx 50.0000)\n" +
            "  (subtitles? #f)\n" +
            "  (custom-future-flag #t)\n" +
            "  (custom-pair alpha 42)\n" +
            "  (secrets\n" +
            "    (cheats #x5 #x1)\n" +
            "    (music\n" +
            "      (village1 #x1)\n" +
            "      (beach #x3)\n" +
            "      )\n" +
            "    )\n" +
            "  )\n";
        WriteUtf8NoBom(fullFile, seedFull);

        var updated = new EditionSettings(150, 4, 0.18f, true, false, false);
        store.Save(Edition.Reimagined, updated);

        List<SExpr> entries = ValidateGoalSettingsFile(
            fullFile,
            allowUnknownKeys: true,
            expectedSettings: updated,
            requireAllManagedKeysPresent: true);

        AssertSettingsEqual(updated, store.Read(Edition.Reimagined), "Round-trip after preserving unknown settings");

        // Unmanaged real game settings must remain intact.
        AssertHasEntry(entries, "aspect-state", ["aspect4x3", "4", "3", "#t"]);
        AssertHasEntry(entries, "window-size", ["1920", "1080"]);
        AssertHasEntry(entries, "game-size", ["2560", "1440"]);
        AssertHasEntry(entries, "discord-rpc?", ["#f"]);
        AssertHasEntry(entries, "first-camera-h-inverted?", ["#f"]);
        AssertHasEntry(entries, "third-camera-v-inverted?", ["#t"]);
        AssertHasEntry(entries, "hinttitles?", ["#t"]);
        AssertHasEntry(entries, "subtitle-speaker", ["auto"]);
        AssertHasEntryPrefix(entries, "memcard-volume-sfx");

        // Unknown future settings must remain intact.
        AssertHasEntry(entries, "custom-future-flag", ["#t"]);
        AssertHasEntry(entries, "custom-pair", ["alpha", "42"]);

        // Nested secrets block must remain structurally intact.
        SExpr? secrets = entries.FirstOrDefault(e => e.IsList && e.HeadAtom == "secrets");
        AssertTrue(secrets is not null, "Nested (secrets ...) block was lost on Save.");
        List<SExpr> secretChildren = secrets!.Items!.Skip(1).ToList();
        AssertHasEntry(secretChildren, "cheats", ["#x5", "#x1"]);
        SExpr? music = secretChildren.FirstOrDefault(e => e.IsList && e.HeadAtom == "music");
        AssertTrue(music is not null, "Nested (music ...) block inside (secrets ...) was lost on Save.");
        List<SExpr> musicChildren = music!.Items!.Skip(1).ToList();
        AssertHasEntry(musicChildren, "village1", ["#x1"]);
        AssertHasEntry(musicChildren, "beach", ["#x3"]);

        // Case 2: Minimal existing file (only 4 keys) -> preserves unmanaged keys while adding managed ones.
        string minimalFile = SettingsFilePath(store, Edition.Faithful);
        Directory.CreateDirectory(Path.GetDirectoryName(minimalFile)!);
        WriteUtf8NoBom(minimalFile,
            "(settings #x1000A00040000\n" +
            "  (fps 150)\n" +
            "  (game-size 2560 1440)\n" +
            "  (vsync #f)\n" +
            "  (discord-rpc? #f)\n" +
            "  )\n");

        var updatedMinimal = new EditionSettings(100, 2, 0.2f, true, false, true);
        store.Save(Edition.Faithful, updatedMinimal);

        List<SExpr> minEntries = ValidateGoalSettingsFile(
            minimalFile,
            allowUnknownKeys: false,
            expectedSettings: updatedMinimal,
            requireAllManagedKeysPresent: true);
        AssertHasEntry(minEntries, "game-size", ["2560", "1440"]);
        AssertHasEntry(minEntries, "discord-rpc?", ["#f"]);
        AssertSettingsEqual(updatedMinimal, store.Read(Edition.Faithful), "Minimal file update round-trip");
    }

    private static void TestInvalidSettingsRejectedWithoutCorruption(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);

        var baseline = new EditionSettings(60, 2, 0.25f, true, false, true);
        store.Save(Edition.Reimagined, baseline);
        string filePath = SettingsFilePath(store, Edition.Reimagined);
        byte[] baselineBytes = File.ReadAllBytes(filePath);

        var invalidCases = new (string Label, EditionSettings Settings)[]
        {
            ("Fps = 0", baseline with { Fps = 0 }),
            ("Fps = -60", baseline with { Fps = -60 }),
            ("Saturation = -1", baseline with { Saturation = -1 }),
            ("Saturation = 101", baseline with { Saturation = 101 }),
            ("Msaa = 0 (OpenGOAL requires power of 2 >= 1)", baseline with { Msaa = 0 }),
            ("Msaa = -2", baseline with { Msaa = -2 }),
            ("Msaa = 3 (non power of 2)", baseline with { Msaa = 3 }),
            ("Deadzone = -0.1", baseline with { Deadzone = -0.1f }),
            ("Deadzone = 1.5", baseline with { Deadzone = 1.5f }),
            ("Deadzone = NaN", baseline with { Deadzone = float.NaN }),
            ("Deadzone = +Infinity", baseline with { Deadzone = float.PositiveInfinity }),
        };

        foreach (var (label, bad) in invalidCases)
        {
            bool threw = false;
            try
            {
                store.Save(Edition.Reimagined, bad);
            }
            catch (NullReferenceException ex)
            {
                throw new CheckFailureException($"Save({label}) threw NullReferenceException instead of a validation error: {ex.Message}");
            }
            catch (Exception)
            {
                threw = true;
            }

            AssertTrue(threw, $"Save({label}) should reject invalid settings with an exception.");
            AssertBytesEqual(baselineBytes, File.ReadAllBytes(filePath),
                $"Save({label}) must not corrupt or overwrite existing pc-settings.gc.");
        }
    }

    private static void TestMalformedFilesHandledSafely(string caseDir)
    {
        var malformedCases = new (string Label, string Content)[]
        {
            ("EmptyFile", ""),
            ("InvalidCameraDistance", "(settings #x1000a00040000 (camera-distance 3))"),
            ("InvalidSaturation", "(settings #x1000a00040000 (color-saturation 101))"),
            ("MalformedSaturation", "(settings #x1000a00040000 (color-saturation 75 50))"),
            ("MalformedCameraDistance", "(settings #x1000a00040000 (camera-distance 1 2))"),
            ("InvalidSmoothMovement", "(settings #x1000a00040000 (smooth-movement? maybe))"),
            ("ExtraSmoothMovementValue", "(settings #x1000a00040000 (smooth-movement? #t #f))"),
            ("TruncatedParens", "(settings #x1000a00040000\n  (fps 150\n"),
            ("GarbageText", "<<< completely invalid non-lisp garbage >>>\0\x01\x02"),
            ("WrongVersionHeader", "(settings #x2000100000000\n  (fps 150)\n)\n"),
            ("InvalidFieldValues", "(settings #x1000a00040000\n  (fps notanint)\n  (msaa 3)\n  (stick-deadzone nope)\n  (vsync maybe)\n)\n"),
        };

        foreach (var (label, content) in malformedCases)
        {
            string root = Path.Combine(caseDir, label);
            Directory.CreateDirectory(root);
            var store = new EditionStore(root);

            string settingsPath = SettingsFilePath(store, Edition.Reimagined);
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            WriteUtf8NoBom(settingsPath, content);
            byte[] originalBytes = File.ReadAllBytes(settingsPath);

            // Read must either fall back to reasonable valid defaults OR throw a controlled non-crash exception,
            // and must NEVER mutate the file on disk.
            try
            {
                EditionSettings readResult = store.Read(Edition.Reimagined);
                AssertReasonableSettings(readResult, $"Read on malformed case '{label}'");
            }
            catch (Exception ex) when (ex is not CheckFailureException and not NullReferenceException
                                           and not IndexOutOfRangeException and not StackOverflowException)
            {
                // Controlled format/validation error is acceptable.
            }

            AssertTrue(File.Exists(settingsPath), $"Read on malformed '{label}' must not delete the file.");
            AssertBytesEqual(originalBytes, File.ReadAllBytes(settingsPath),
                $"Read on malformed '{label}' must remain read-only.");

            // Save after malformed file must either recover cleanly to a valid GOAL file or fail cleanly without crashing.
            var recovery = new EditionSettings(100, 4, 0.2f, true, false, false);
            bool saveSucceeded = false;
            try
            {
                store.Save(Edition.Reimagined, recovery);
                saveSucceeded = true;
            }
            catch (Exception ex) when (ex is not NullReferenceException and not IndexOutOfRangeException and not StackOverflowException)
            {
                // Refusing to clobber malformed file is also acceptable if original file stays intact.
                AssertBytesEqual(originalBytes, File.ReadAllBytes(settingsPath),
                    $"Failed Save on malformed '{label}' must not leave partial writes.");
            }

            if (saveSucceeded)
            {
                ValidateGoalSettingsFile(settingsPath, allowUnknownKeys: false, expectedSettings: recovery, requireAllManagedKeysPresent: true);
                AssertSettingsEqual(recovery, store.Read(Edition.Reimagined), $"Recovery round-trip after malformed '{label}'");
            }
        }
    }

    private static void TestPs2Look(string caseDir)
    {
        const string flag = "--rejak-ps2-look";
        var root = Path.Combine(caseDir, "proj");
        CreateValidSyntheticRoot(root);
        var store = new EditionStore(root);
        var player = store.Read(Edition.Faithful) with { Fps = 150, Msaa = 4 };
        store.Save(Edition.Faithful, player);
        var file = Path.Combine(store.ProfilePath(Edition.Faithful), "OpenGOAL", "jak1", "settings", "pc-settings.gc");
        var before = File.ReadAllText(file);
        AssertTrue(!store.Prepare(Edition.Faithful).ArgumentList.Contains(flag), "Off adds no option");
        foreach (var look in new[] { Ps2Look.Ps2, Ps2Look.Tv, Ps2Look.Off })
        {
            store.Save(Edition.Faithful, player with { Look = look });
            AssertEqual(look, store.Read(Edition.Faithful).Look, "Saved look");
            AssertEqual(before, File.ReadAllText(file), "The player's own graphics settings");
            var args = store.Prepare(Edition.Faithful).ArgumentList;
            var at = args.IndexOf(flag);
            AssertEqual(look == Ps2Look.Off ? "" : ((int)look).ToString(), at < 0 ? "" : args[at + 1], "Look option");
            AssertTrue(at < args.IndexOf("--"), "Look is a runtime option");
            AssertEqual(Ps2Look.Off, store.Read(Edition.Reimagined).Look, "Editions stay separate");
        }
    }

    private static void TestReimaginedLaunchFlags(string caseDir)
    {
        const string flag = "--reimagined-terrain";
        const string gameplay = "-reimagined";
        var root = Path.Combine(caseDir, "Separate terrain settings");
        CreateValidSyntheticRoot(root);
        var store = new EditionStore(root);
        foreach (var edition in new[] { Edition.Faithful, Edition.Reimagined, Edition.Faithful })
        {
            var args = store.Prepare(edition).ArgumentList;
            AssertEqual(edition == Edition.Reimagined ? 1 : 0, args.Count(arg => arg == flag),
                $"Terrain flag count for {edition}");
            AssertTrue(args.IndexOf(flag) < args.IndexOf("--"), "Terrain is a runtime option");
            AssertEqual(edition == Edition.Reimagined ? 1 : 0, args.Count(arg => arg == gameplay),
                $"Gameplay flag count for {edition}");
            if (edition == Edition.Reimagined)
                AssertTrue(args.IndexOf(gameplay) > args.IndexOf("--"), "Gameplay is a Jak 1 boot option");
        }
    }

    private static void TestPrepareProcessStartInfoAndStartingSettings(string caseDir)
    {
        // Include spaces in the synthetic root path to verify ArgumentList quoting/path handling.
        string root = Path.Combine(caseDir, "ReJak Synthetic Root");
        CreateValidSyntheticRoot(root);
        var store = new EditionStore(root);

        foreach (Edition edition in new[] { Edition.Faithful, Edition.Reimagined })
        {
            EditionSettings expectedStarting = store.Read(edition);
            ProcessStartInfo psi = store.Prepare(edition);

            AssertTrue(psi is not null, $"Prepare({edition}) returned null ProcessStartInfo.");
            string expectedExe = Path.Combine(Path.GetFullPath(root), "out", "build", "Release", "bin", "ReJak.exe");
            AssertTrue(Path.IsPathFullyQualified(psi!.FileName),
                $"Prepare({edition}).FileName must be absolute, got '{psi.FileName}'.");
            AssertPathsEqual(expectedExe, psi.FileName, $"Prepare({edition}).FileName");

            AssertTrue(Path.IsPathFullyQualified(psi.WorkingDirectory),
                $"Prepare({edition}).WorkingDirectory must be absolute, got '{psi.WorkingDirectory}'.");
            AssertPathsEqual(root, psi.WorkingDirectory, $"Prepare({edition}).WorkingDirectory");

            AssertTrue(!psi.UseShellExecute, $"Prepare({edition}).UseShellExecute must be false when using ArgumentList.");
            AssertTrue(string.IsNullOrEmpty(psi.Arguments),
                $"Prepare({edition}) must use ArgumentList rather than legacy Arguments string, got '{psi.Arguments}'.");

            ValidateLaunchArguments(psi.ArgumentList, root, store.ProfilePath(edition), edition);

            string settingsPath = SettingsFilePath(store, edition);
            if (edition == Edition.Reimagined)
            {
                // Reimagined MUST have a valid pc-settings.gc on disk after Prepare so the engine boots with enhanced options.
                AssertTrue(File.Exists(settingsPath),
                    $"Prepare(Reimagined) must ensure starting pc-settings.gc exists at '{settingsPath}'.");
                ValidateGoalSettingsFile(settingsPath, allowUnknownKeys: false, expectedSettings: expectedStarting, requireAllManagedKeysPresent: false);
            }
            else if (File.Exists(settingsPath))
            {
                ValidateGoalSettingsFile(settingsPath, allowUnknownKeys: false, expectedSettings: expectedStarting, requireAllManagedKeysPresent: false);
            }

            AssertSettingsEqual(expectedStarting, store.Read(edition), $"Settings after Prepare({edition})");
        }

        // A pre-existing profile with missing keys still uses the game's defaults.
        var minimal = SettingsFilePath(store, Edition.Faithful);
        WriteUtf8NoBom(minimal, "(settings #x1000A00040000\n  (game-size 1280 720)\n)\n");
        var before = File.ReadAllBytes(minimal);
        _ = store.Prepare(Edition.Faithful);
        AssertEqual(60, store.Read(Edition.Faithful).Fps, "Missing fps keeps the engine default");
        AssertEqual(true, store.Read(Edition.Faithful).VSync, "Missing vsync keeps the engine default");
        AssertBytesEqual(before, File.ReadAllBytes(minimal), "Existing profile preserved");

        // Calling Prepare again after user customization must not clobber user choices.
        var custom = new EditionSettings(100, 8, 0.14f, false, true, true);
        store.Save(Edition.Reimagined, custom);
        _ = store.Prepare(Edition.Reimagined);
        AssertSettingsEqual(custom, store.Read(Edition.Reimagined), "Second Prepare(Reimagined) must preserve customized settings");
    }

    private static void TestPrepareValidatesMissingFilesAndBlockedProfile(string caseDir)
    {
        // 1. Nonexistent root directory
        {
            string missingRoot = Path.Combine(caseDir, "does-not-exist");
            var store = new EditionStore(missingRoot);
            AssertThrows(() => store.Prepare(Edition.Faithful), "Prepare on nonexistent root");
            AssertThrows(() => store.Prepare(Edition.Reimagined), "Prepare(Reimagined) on nonexistent root");
        }

        // 2. Missing ReJak.exe
        {
            string root = Path.Combine(caseDir, "missing-exe");
            CreateValidSyntheticRoot(root, Path.Combine("out", "build", "Release", "bin", "ReJak.exe"));
            var store = new EditionStore(root);
            AssertThrows(() => store.Prepare(Edition.Faithful), "Prepare without ReJak.exe");
            AssertThrows(() => store.Prepare(Edition.Reimagined), "Prepare(Reimagined) without ReJak.exe");
        }

        // 3. Missing KERNEL.CGO
        {
            string root = Path.Combine(caseDir, "missing-kernel-cgo");
            CreateValidSyntheticRoot(root, Path.Combine("out", "jak1", "iso", "KERNEL.CGO"));
            var store = new EditionStore(root);
            AssertThrows(() => store.Prepare(Edition.Faithful), "Prepare without KERNEL.CGO");
        }

        // 4. Missing GAME.CGO
        {
            string root = Path.Combine(caseDir, "missing-game-cgo");
            CreateValidSyntheticRoot(root, Path.Combine("out", "jak1", "iso", "GAME.CGO"));
            var store = new EditionStore(root);
            AssertThrows(() => store.Prepare(Edition.Reimagined), "Prepare without GAME.CGO");
        }

        // 5. Missing fr3 directory
        {
            string root = Path.Combine(caseDir, "missing-fr3");
            CreateValidSyntheticRoot(root, Path.Combine("out", "jak1", "fr3"));
            var store = new EditionStore(root);
            AssertThrows(() => store.Prepare(Edition.Reimagined), "Prepare without out/jak1/fr3");
        }

        // 6. Missing out/jak1 completely
        {
            string root = Path.Combine(caseDir, "missing-jak1-data");
            CreateValidSyntheticRoot(root, Path.Combine("out", "jak1"));
            var store = new EditionStore(root);
            AssertThrows(() => store.Prepare(Edition.Faithful), "Prepare without out/jak1");
        }

        // 7. Regular file blocking .rejak-player
        {
            string root = Path.Combine(caseDir, "blocked-faithful");
            CreateValidSyntheticRoot(root);
            WriteUtf8NoBom(Path.Combine(root, ".rejak-player"), "blocker");
            var store = new EditionStore(root);
            AssertThrows(() => store.Prepare(Edition.Faithful), "Prepare when file blocks .rejak-player");
        }

        // 8. Regular file blocking .rejak-reimagined
        {
            string root = Path.Combine(caseDir, "blocked-reimagined");
            CreateValidSyntheticRoot(root);
            WriteUtf8NoBom(Path.Combine(root, ".rejak-reimagined"), "blocker");
            var store = new EditionStore(root);
            AssertThrows(() => store.Prepare(Edition.Reimagined), "Prepare when file blocks .rejak-reimagined");
        }
    }

    private static void TestPrepareRequiresRuntimeDlls(string caseDir)
    {
        string bin = Path.Combine("out", "build", "Release", "bin");
        foreach (string dll in new[]
                 {
                     "avcodec-63", "avformat-63", "avutil-61", "libtinyfiledialogs", "lzokay", "replxx", "sqlite3",
                     "tree-sitter",
                 })
        {
            string root = Path.Combine(caseDir, $"no-{dll}");
            CreateValidSyntheticRoot(root, Path.Combine(bin, dll + ".dll"));
            var store = new EditionStore(root);
            var error = AssertThrows<FileNotFoundException>(() => store.Prepare(Edition.Reimagined), $"Prepare without {dll}.dll");
            AssertTrue(error.Message.Contains(dll.Split('-')[0], StringComparison.Ordinal),
                $"The error should name {dll}, got '{error.Message}'.");
            AssertTrue(!Directory.Exists(store.ProfilePath(Edition.Reimagined)), $"Prepare without {dll}.dll must not write a profile.");

            // An empty file is as useless as a missing one.
            WriteBytes(Path.Combine(root, bin, dll + ".dll"), []);
            AssertThrows<FileNotFoundException>(() => store.Prepare(Edition.Reimagined), $"Prepare with empty {dll}.dll");
        }

        string upgraded = Path.Combine(caseDir, "other-ffmpeg");
        CreateValidSyntheticRoot(upgraded, Path.Combine(bin, "avcodec-63.dll"));
        WriteUtf8NoBom(Path.Combine(upgraded, bin, "avcodec-64.dll"), "synthetic");
        _ = new EditionStore(upgraded).Prepare(Edition.Reimagined);
    }

    private static void TestPrepareSeedsKeyboardOnAndDiscordOff(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        CreateValidSyntheticRoot(root);
        var store = new EditionStore(root);
        foreach (Edition edition in new[] { Edition.Faithful, Edition.Reimagined })
        {
            _ = store.Prepare(edition);
            List<SExpr> entries = ValidateGoalSettingsFile(
                SettingsFilePath(store, edition), allowUnknownKeys: false, store.Read(edition), requireAllManagedKeysPresent: true);
            AssertHasEntry(entries, "discord-rpc?", ["#t"]);

            string input = JsonFilePath(store, edition, "input-settings.json");
            using (var json = JsonDocument.Parse(File.ReadAllBytes(input)))
                AssertTrue(json.RootElement.GetProperty("keyboard_enabled").GetBoolean(), $"{edition} must start with the keyboard on.");

            // A player's own choice survives the next launch.
            byte[] choice = Encoding.UTF8.GetBytes("{\"keyboard_enabled\": false}");
            WriteBytes(input, choice);
            _ = store.Prepare(edition);
            AssertBytesEqual(choice, File.ReadAllBytes(input), $"Second Prepare({edition}) input-settings.json");
        }
    }

    private static void TestPrepareRejectsMalformedJson(string caseDir)
    {
        int index = 0;
        foreach (string name in new[] { "input-settings.json", "display-settings.json" })
        foreach (string content in new[] { "", "{\"keyboard_enabled\": tr", "[]", "{} trailing" })
        foreach (Edition edition in new[] { Edition.Faithful, Edition.Reimagined })
        {
            string root = Path.Combine(caseDir, $"json-{++index:D2}");
            CreateValidSyntheticRoot(root);
            var store = new EditionStore(root);
            string path = JsonFilePath(store, edition, name);
            WriteUtf8NoBom(path, content);
            byte[] original = File.ReadAllBytes(path);

            string context = $"Prepare({edition}) with {name} '{content}'";
            AssertThrows<InvalidDataException>(() => store.Prepare(edition), context);
            AssertBytesEqual(original, File.ReadAllBytes(path), context);
            AssertEqual(1, Directory.GetFiles(Path.GetDirectoryName(path)!).Length, $"{context} must not write other files; count");
        }
    }

    private static GameAction ActionNamed(Controls controls, string name) => controls.Actions.Single(action => action.Name == name);

    private static void AssertControl(string expected, Controls controls, string action, Device device) =>
        AssertEqual(expected, controls.Describe(ActionNamed(controls, action), device) ?? "-", $"{action}, {device}");

    private static void TestControlsNewProfile(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);
        var controls = store.ReadControls(Edition.Faithful);
        foreach (var action in controls.Actions)
        foreach (var device in new[] { Device.Keyboard, Device.Controller }.Where(device => Controls.CanAssign(action, device)))
            AssertTrue(controls.Describe(action, device) is not null, $"{action.Name} needs a default for {device}.");
        AssertControl("W", controls, "Move forward", Device.Keyboard);
        AssertControl("J", controls, "Camera left", Device.Keyboard);
        AssertControl("L", controls, "Camera right", Device.Keyboard);
        AssertControl("Enter / Esc", controls, "Pause menu", Device.Keyboard);
        AssertControl("Left click", controls, "Spin / Confirm", Device.Mouse);
        AssertControl("Right click", controls, "Punch / Back", Device.Mouse);
        AssertControl("A", controls, "Jump / Confirm", Device.Controller);
        AssertControl("LT", controls, "Show items", Device.Controller);
        AssertEqual("Cross", controls.Describe(ActionNamed(controls, "Jump / Confirm"), Device.Controller, "playstation"), "PlayStation name");

        // The Original camera reverses the stick, so the same keys look the other way.
        store.Save(Edition.Faithful, store.Read(Edition.Faithful) with { InvertCameraX = true });
        AssertControl("L", store.ReadControls(Edition.Faithful), "Camera left", Device.Keyboard);

        store.SaveControls(Edition.Faithful, controls);
        AssertTrue(!File.Exists(JsonFilePath(store, Edition.Faithful, "input-settings.json")), "Unchanged controls must not write a file.");
        controls.Assign(ActionNamed(controls, "Look around / Back"), Device.Keyboard, 'v');
        store.SaveControls(Edition.Faithful, controls);
        using var json = JsonDocument.Parse(File.ReadAllBytes(JsonFilePath(store, Edition.Faithful, "input-settings.json")));
        AssertTrue(json.RootElement.GetProperty("keyboard_enabled").GetBoolean(), "A new file must keep the keyboard on.");
    }

    private static void TestControlsAssignSwapAndClear(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);
        var controls = store.ReadControls(Edition.Faithful);
        void Assign(string action, Device device, int code, bool trigger = false) =>
            controls.Assign(ActionNamed(controls, action), device, code, trigger);

        Assign("Jump / Confirm", Device.Keyboard, 'x');          // A free key.
        Assign("Spin / Confirm", Device.Keyboard, 'f');          // Punch had it, so they swap.
        Assign("Crouch / Roll", Device.Keyboard, 'w');           // Move forward had it.
        Assign("Punch / Back", Device.Keyboard, Keys.Escape);    // Pause keeps its other key.
        Assign("Jump / Confirm", Device.Mouse, 1);               // Jump had no mouse button to give back.
        Assign("Jump / Confirm", Device.Controller, 5, true);    // A trigger and a button.
        Assign("Freeze game", Device.Controller, 4);             // Already its own.
        for (int pass = 0; pass < 2; pass++)
        {
            AssertControl("X", controls, "Jump / Confirm", Device.Keyboard);
            AssertControl("F", controls, "Spin / Confirm", Device.Keyboard);
            AssertControl("Esc", controls, "Punch / Back", Device.Keyboard);
            AssertControl("Enter", controls, "Pause menu", Device.Keyboard);
            AssertControl("W", controls, "Crouch / Roll", Device.Keyboard);
            AssertControl("Q", controls, "Move forward", Device.Keyboard);
            AssertControl("Left click", controls, "Jump / Confirm", Device.Mouse);
            AssertControl("-", controls, "Spin / Confirm", Device.Mouse);
            AssertControl("RT", controls, "Jump / Confirm", Device.Controller);
            AssertControl("A", controls, "Show items 2", Device.Controller);
            AssertControl("View", controls, "Freeze game", Device.Controller);
            store.SaveControls(Edition.Faithful, controls);
            controls = store.ReadControls(Edition.Faithful);
        }

        // Repeated swaps never leave a key or button on two actions.
        var random = new Random(5);
        int[] keys = ['w', 'a', 'x', ' ', 'f', Keys.Up, Keys.Escape, '\r', 'q'];
        for (int i = 0; i < 500; i++)
        {
            controls.Assign(controls.Actions[random.Next(controls.Actions.Count)], Device.Keyboard, keys[random.Next(keys.Length)]);
            var names = controls.Actions.Select(action => controls.Describe(action, Device.Keyboard)).ToArray();
            AssertTrue(names.All(name => name is not null), "Every action needs a key after a swap.");
            var used = names.SelectMany(name => name!.Split(" / ")).ToArray();
            AssertEqual(used.Length, used.Distinct().Count(), "Keys used twice");
        }

        controls.Clear(ActionNamed(controls, "Jump / Confirm"), Device.Mouse);
        AssertControl("-", controls, "Jump / Confirm", Device.Mouse);
        controls.Reset();
        AssertControl("Space", controls, "Jump / Confirm", Device.Keyboard);
        AssertControl("Left click", controls, "Spin / Confirm", Device.Mouse);
        AssertControl("A", controls, "Jump / Confirm", Device.Controller);
    }

    private static void TestControlsKeepTheRestOfTheFile(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);
        string file = JsonFilePath(store, Edition.Faithful, "input-settings.json");
        const string Stick = """[[0,[{"minimum_in_range":false,"modifiers":{},"pad_data_index":2}]]]""";
        string Pad(int jump) => $$$"""{"analog_axii":{{{Stick}}},"button_axii":[],"buttons":[[{{{jump}}},[{"minimum_in_range":false,"modifiers":{},"pad_data_index":14}]]],"device_type":0}""";
        WriteUtf8NoBom(file, $$$"""
            { // The game allows comments.
              "axis_scale": 1.25, "keyboard_enabled": false, "from_a_later_version": [1, 2],
              "last_selected_controller_guid": "bbb", "controller_port_mapping": {"aaa": 0, "bbb": 0},
              "controller_binds": {"aaa": {{{Pad(1)}}}, "bbb": {{{Pad(3)}}}},
              "keyboard_binds": {"analog_axii": [], "button_axii": [], "device_type": 1,
                "buttons": [[4294967295,[{"minimum_in_range":false,"modifiers":{},"pad_data_index":0}]],
                            [101,[{"minimum_in_range":false,"modifiers":{"need_shift":true},"pad_data_index":14}]]]}
            }
            """);
        var controls = store.ReadControls(Edition.Faithful);
        AssertControl("Shift + E", controls, "Jump / Confirm", Device.Keyboard);
        AssertControl("Y", controls, "Jump / Confirm", Device.Controller);

        controls.Assign(ActionNamed(controls, "Jump / Confirm"), Device.Controller, 2);
        store.SaveControls(Edition.Faithful, controls);
        using var json = JsonDocument.Parse(File.ReadAllBytes(file));
        var saved = json.RootElement;
        AssertEqual(1.25, saved.GetProperty("axis_scale").GetDouble(), "Axis scale");
        AssertTrue(!saved.GetProperty("keyboard_enabled").GetBoolean(), "Keyboard choice");
        AssertEqual(2, saved.GetProperty("from_a_later_version").GetArrayLength(), "Unknown key");
        AssertEqual(4294967295u, saved.GetProperty("keyboard_binds").GetProperty("buttons")[0][0].GetUInt32(), "Untouched keyboard");
        foreach (var layout in new[]
                 {
                     saved.GetProperty("controller_default_binds"), saved.GetProperty("controller_binds").GetProperty("aaa"),
                     saved.GetProperty("controller_binds").GetProperty("bbb"),
                 })
            AssertEqual(2, layout.GetProperty("buttons")[0][0].GetInt32(), "Every controller gets the layout");
        AssertEqual(2, saved.GetProperty("controller_binds").GetProperty("bbb").GetProperty("analog_axii")[0][1][0]
            .GetProperty("pad_data_index").GetInt32(), "Sticks stay as they were");
        AssertTrue(!File.Exists(JsonFilePath(store, Edition.Reimagined, "input-settings.json")), "The other edition keeps its own controls.");
    }

    private static void TestControlsDamagedFiles(string caseDir)
    {
        string[] damaged =
        [
            "{", "[]", """{"keyboard_binds": 3}""", """{"keyboard_binds": {"buttons": [[1]]}}""",
            """{"mouse_binds": {"buttons": [["a", []]]}}""", """{"controller_binds": {"a": {"buttons": [[1, [{}]]]}}}""",
        ];
        for (int i = 0; i < damaged.Length; i++)
        {
            string root = Path.Combine(caseDir, $"proj-{i}");
            Directory.CreateDirectory(root);
            var store = new EditionStore(root);
            string file = JsonFilePath(store, Edition.Faithful, "input-settings.json");
            WriteUtf8NoBom(file, damaged[i]);
            AssertThrows<InvalidDataException>(() => store.ReadControls(Edition.Faithful), damaged[i]);
            AssertEqual(damaged[i], File.ReadAllText(file), "Damaged file");
        }
    }

    private static void TestControlsKeyCodes(string caseDir)
    {
        // Values from SDL_keycode.h. The second number is the Windows virtual key.
        foreach (var (name, key, code) in new[]
                 {
                     ("A", 0x41, 0x61), ("5", 0x35, 0x35), ("Space", 0x20, 0x20), ("Delete", 0x2E, 0x7F), ("F1", 0x70, 0x4000003A),
                     ("F12", 0x7B, 0x40000045), ("F13", 0x7C, 0x40000068), ("Up", 0x26, 0x40000052), ("Right", 0x27, 0x4000004F),
                     ("Num 1", 0x61, 0x40000059), ("Num 9", 0x69, 0x40000061), ("Num 0", 0x60, 0x40000062), ("Num +", 0x6B, 0x40000057),
                     ("Left Shift", 0xA0, 0x400000E1), ("Right Alt", 0xA5, 0x400000E6), ("Caps Lock", 0x14, 0x40000039),
                     ("Page Down", 0x22, 0x4000004E), ("Comma", 0xBC, 0x2C),
                 })
        {
            AssertEqual<int?>(code, Keys.FromVirtualKey(key, _ => ','), $"Code for {name}");
            AssertEqual(name, Keys.Name(code), $"Name for {name}");
        }
        AssertEqual<int?>(null, Keys.FromVirtualKey(0x5B, _ => 0), "The Windows key");
        AssertEqual<int?>(null, Keys.FromVirtualKey(0xBA, _ => 0), "A key that types nothing");
        AssertEqual<int?>('^', Keys.FromVirtualKey(0xDC, _ => unchecked((int)0x8000005E)), "A dead key");
    }

    private static void TestMouseSettings(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        Directory.CreateDirectory(root);
        var store = new EditionStore(root);
        var fresh = store.Read(Edition.Faithful);
        AssertTrue(fresh is { Mouse: true, MouseCamera: true, InvertCameraX: false, MouseX: 15, MouseY: 10 }, $"New profile: {fresh}");
        store.Save(Edition.Faithful, fresh);
        string file = SettingsFilePath(store, Edition.Faithful);
        ValidateGoalSettingsFile(file, allowUnknownKeys: false, fresh, requireAllManagedKeysPresent: true);
        AssertTrue(!File.ReadAllText(file).Contains("mouse-", StringComparison.Ordinal), "The game's own mouse defaults are not written");

        // Profiles from before this page keep the mouse off. Their negative speed is the same speed.
        const string Old = "(settings #x1000A00040000\n  (fps 120)\n  (mouse-enabled? #f)\n  (mouse-camera? #f)\n  (mouse-xsens -15.0000)\n  (mouse-ysens 10.0000)\n  )\n";
        WriteUtf8NoBom(file, Old);
        var old = store.Read(Edition.Faithful);
        AssertTrue(old is { Mouse: false, MouseCamera: false, MouseX: 15 }, $"Old profile: {old}");
        store.Save(Edition.Faithful, old with { Mouse = true, MouseCamera = true, MouseX = 22.5f });
        AssertTrue(File.ReadAllText(file).Contains("(mouse-xsens 22.5000)", StringComparison.Ordinal), "Changed speed");
        AssertTrue(store.Read(Edition.Faithful) is { Mouse: true, MouseCamera: true, MouseX: 22.5f, MouseY: 10 }, "Changed mouse");
        WriteUtf8NoBom(file, Old.Replace("-15.0000", "0.0000", StringComparison.Ordinal));
        AssertTrue(store.Read(Edition.Faithful) is { MouseX: 15 }, "A saved speed of 0 is repaired");
        AssertThrows<ArgumentException>(() => store.Save(Edition.Faithful, old with { MouseX = float.NaN }), "Mouse speed that isn't a number");
    }

    private static void TestSaveKeepsFpsAheadOfVsync(string caseDir)
    {
        var on = new EditionSettings(100, 4, 0.2f, true, false, true);
        const string Rest = "  (msaa 4)\n  (stick-deadzone 0.2000)\n  (third-camera-h-inverted? #f)\n  (subtitles? #t)\n  )\n";
        const string Head = "(settings #x1000A00040000\n";
        const string Middle = "\n\t(custom-pair  alpha 42)\r\n  (secrets (cheats #x5 #x1))\n  ";
        var cases = new (string Label, string Before, string After, EditionSettings Settings)[]
        {
            ("values unchanged", $"{Head}  (vsync #t){Middle}(fps 100)\n{Rest}", $"{Head}  (fps 100){Middle}(vsync #t)\n{Rest}", on),
            ("both changed", $"{Head}  (vsync #f){Middle}(fps 60)\n{Rest}", $"{Head}  (fps 100){Middle}(vsync #t)\n{Rest}", on),
            ("repeated fps", $"{Head}  (fps 60)\n  (vsync #t){Middle}(fps 100)\n{Rest}",
                $"{Head}  (fps 100)\n  (fps 100){Middle}(vsync #t)\n{Rest}", on),
            ("already ordered", $"{Head}  (fps 100){Middle}(vsync #t)\n{Rest}", $"{Head}  (fps 100){Middle}(vsync #t)\n{Rest}", on),
            // Loading fps never turns vsync on, so this order is harmless and stays as written.
            ("vsync off", $"{Head}  (vsync #t){Middle}(fps 60)\n{Rest}", $"{Head}  (vsync #f){Middle}(fps 100)\n{Rest}",
                on with { VSync = false }),
            ("fps missing", $"{Head}  (vsync #t){Middle}\n{Rest}",
                $"{Head.TrimEnd('\n')}\r\n  (fps 100)\n  (vsync #t){Middle}\n{Rest}", on),
        };
        for (int i = 0; i < cases.Length; i++)
        {
            var (label, before, after, settings) = cases[i];
            string root = Path.Combine(caseDir, $"order-{i + 1}");
            Directory.CreateDirectory(root);
            var store = new EditionStore(root);
            string path = SettingsFilePath(store, Edition.Reimagined);
            WriteUtf8NoBom(path, before);
            store.Save(Edition.Reimagined, settings);
            AssertEqual(after, File.ReadAllText(path), label);
            AssertSettingsEqual(settings, store.Read(Edition.Reimagined), label);
            store.Save(Edition.Reimagined, settings);
            AssertEqual(after, File.ReadAllText(path), $"{label}, saved again");
        }
    }

    private static void TestRelativeRootAndBlankRoot(string caseDir)
    {
        AssertThrows(() => _ = new EditionStore(""), "EditionStore(\"\")");
        AssertThrows(() => _ = new EditionStore("   "), "EditionStore(\"   \")");

        string absRoot = Path.Combine(caseDir, "rel-proj");
        CreateValidSyntheticRoot(absRoot);
        string relRoot = Path.GetRelativePath(Environment.CurrentDirectory, absRoot);

        var store = new EditionStore(relRoot);
        string faithfulProfile = store.ProfilePath(Edition.Faithful);
        AssertTrue(Path.IsPathFullyQualified(faithfulProfile),
            $"ProfilePath from relative root must still be absolute, got '{faithfulProfile}'.");
        AssertPathsEqual(Path.Combine(absRoot, ".rejak-player"), faithfulProfile, "Relative-root ProfilePath");

        ProcessStartInfo psi = store.Prepare(Edition.Reimagined);
        AssertTrue(Path.IsPathFullyQualified(psi.FileName), "Prepare.FileName from relative root must be absolute.");
        AssertTrue(Path.IsPathFullyQualified(psi.WorkingDirectory), "Prepare.WorkingDirectory from relative root must be absolute.");
        ValidateLaunchArguments(psi.ArgumentList, absRoot, store.ProfilePath(Edition.Reimagined), Edition.Reimagined);
    }

    private static void TestDebugCheckpointsMatchTheCampaign(string caseDir)
    {
        string source = File.ReadAllText(Path.Combine(
            FindRepoRoot(), "goal_src", "jak1", "engine", "level", "level-info.gc"));
        string[] special =
        [
            "game-start", "village1-intro", "village1-demo-convo", "intro-start", "demo-start", "title-start",
            "halfpipe", "test-zone-start",
        ];
        var defined = Regex.Matches(source, @"'continue-point\s+:name ""([^""]+)""").Select(m => m.Groups[1].Value).ToArray();
        AssertTrue(special.All(defined.Contains), "Every excluded entry must exist in level-info.gc.");

        var spots = DebugCheckpoints.Levels.SelectMany(level => level.Spots).ToArray();
        var expected = defined.Except(special).Order(StringComparer.Ordinal).ToArray();
        var listed = spots.Select(spot => spot.Id).Order(StringComparer.Ordinal).ToArray();
        AssertEqual(string.Join(' ', expected), string.Join(' ', listed), "Debug checkpoints");
        AssertTrue(listed.All(id => Regex.IsMatch(id, @"\A[a-z0-9-]+\z")), "IDs are lowercase ASCII.");
        AssertTrue(listed.All(DebugCheckpoints.Contains), "Every listed ID must be accepted.");

        AssertEqual(DebugCheckpoints.Levels.Count, DebugCheckpoints.Levels.Select(l => l.Name).Distinct().Count(), "Level names");
        foreach (var level in DebugCheckpoints.Levels)
        {
            AssertTrue(level.Spots.Length is > 0 and <= 10, $"{level.Name} must fit the picker.");
            AssertEqual(level.Spots.Length, level.Spots.Select(spot => spot.Name).Distinct().Count(), $"{level.Name} spot names");
        }
    }

    private static void TestDebugTravelMenuMatchesTheLauncher(string caseDir)
    {
        string source = File.ReadAllText(Path.Combine(
            FindRepoRoot(), "goal_src", "jak1", "pc", "debug", "default-menu-pc.gc"));
        // Drop comments first so a commented-out row can't count as a destination.
        // This file uses no character literals or block comments inside the template.
        source = Regex.Replace(source, @"(""(?:\\.|[^""\\])*"")|;[^\r\n]*", m => m.Groups[1].Value);
        var roots = Regex.Matches(source, @"\(\s*menu\s+""ReJak""");
        AssertEqual(1, roots.Count, "ReJak menu count");

        var rows = ReadMenuForms(source, roots[0].Index);
        AssertEqual(
            "Health|Orbs|Power Cells|Invincible|Blue Eco|Red Eco|Yellow Eco|Green Eco|Travel|Retry spot",
            string.Join('|', rows.Select(MenuLabel)),
            "ReJak menu rows");

        string travel = rows[^2];
        AssertTrue(Regex.IsMatch(travel, @"\A\(\s*menu\s"), "Travel must be a submenu.");
        AssertTrue(Regex.IsMatch(rows[^1], @"\A\(\s*function\s+""Retry spot""\s+#f\s+dm-rejak-travel\s*\)\z"),
            "Retry must use the last selected checkpoint.");
        var actual = new List<string>();
        foreach (string area in ReadMenuForms(travel, 0))
        {
            AssertTrue(Regex.IsMatch(area, @"\A\(\s*menu\s"), $"{MenuLabel(area)} must be a submenu.");
            actual.Add(MenuLabel(area));
            foreach (string spot in ReadMenuForms(area, 0))
            {
                var match = Regex.Match(
                    spot, @"\A\(\s*function\s+""([^""]+)""\s+""([^""]+)""\s+dm-rejak-travel\s*\)\z");
                AssertTrue(match.Success, $"Unexpected Travel row: {spot}");
                actual.Add($"  {match.Groups[1].Value} = {match.Groups[2].Value}");
            }
        }

        // In the Jak 1 font, ASCII apostrophe displays a kana character.
        static string GameLabel(string name) => name.Replace("'", @"\c12");
        var expected = DebugCheckpoints.Levels.SelectMany(level =>
            level.Spots.Select(spot => $"  {GameLabel(spot.Name)} = {spot.Id}").Prepend(GameLabel(level.Name))).ToArray();
        for (int i = 0; i < Math.Max(expected.Length, actual.Count); i++)
        {
            AssertEqual(
                expected.ElementAtOrDefault(i) ?? "(end)",
                actual.ElementAtOrDefault(i) ?? "(end)",
                $"Travel menu entry {i + 1}");
        }
    }

    private static string MenuLabel(string form) =>
        Regex.Match(form, @"\A\(\s*[^\s()""]+\s+""([^""]*)""").Groups[1].Value;

    /// <summary>Returns the direct child lists of the list that opens at <paramref name="start"/>.</summary>
    private static List<string> ReadMenuForms(string source, int start)
    {
        var forms = new List<string>();
        int depth = 0;
        int childStart = 0;
        bool quoted = false;
        for (int i = start; i < source.Length; i++)
        {
            char c = source[i];
            if (quoted)
            {
                if (c == '\\') i++;
                else if (c == '"') quoted = false;
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == '(')
            {
                if (++depth == 2) childStart = i;
            }
            else if (c == ')')
            {
                if (--depth == 1) forms.Add(source[childStart..(i + 1)]);
                if (depth == 0) return forms;
            }
        }

        throw new CheckFailureException("Unclosed menu in default-menu-pc.gc.");
    }

    private static string DebugSettings(EditionStore store, string name = "pc-settings.gc") =>
        Path.Combine(store.DebugProfilePath, "OpenGOAL", "jak1", "settings", name);

    private static void TestDebugLaunchContractAndFirstRun(string caseDir)
    {
        string root = Path.Combine(caseDir, "ReJak Debug Root");
        CreateValidSyntheticRoot(root);
        var store = new EditionStore(root);
        AssertPathsEqual(Path.Combine(root, ".rejak-debug"), store.DebugProfilePath, "Debug profile");
        AssertTrue(!Directory.Exists(store.DebugProfilePath), "Reading the path must not create it.");

        foreach (var spot in DebugCheckpoints.Levels.SelectMany(level => level.Spots))
        {
            var start = store.PrepareDebug(spot.Id);
            string[] expected =
            [
                "--game", "jak1", "--proj-path", root, "--config-path", Path.Combine(root, ".rejak-debug"),
                "--rejak-debug", spot.Id, "--", "-boot", "-debug", "-fakeiso",
            ];
            AssertEqual(string.Join('\n', expected), string.Join('\n', start.ArgumentList), $"Arguments for {spot.Id}");
            AssertPathsEqual(Path.Combine(root, "out", "build", "Release", "bin", "ReJak.exe"), start.FileName, "Executable");
            AssertPathsEqual(root, start.WorkingDirectory, "Working directory");
            AssertTrue(!start.UseShellExecute && start.CreateNoWindow && start.Arguments.Length == 0, "Process options");
        }

        var entries = ValidateGoalSettingsFile(DebugSettings(store), allowUnknownKeys: false,
            new EditionSettings(120, 1, 0.3f, false, false, false), requireAllManagedKeysPresent: true);
        AssertHasEntry(entries, "discord-rpc?", ["#t"]);
        using (var json = JsonDocument.Parse(File.ReadAllBytes(DebugSettings(store, "input-settings.json"))))
            AssertTrue(json.RootElement.GetProperty("keyboard_enabled").GetBoolean(), "The keyboard must be on.");

        // Whatever is changed in the debug game stays as it was left.
        WriteUtf8NoBom(DebugSettings(store), "(settings #x1000A00040000\n  (fps 60)\n)\n");
        WriteUtf8NoBom(DebugSettings(store, "input-settings.json"), "{\"keyboard_enabled\": false}");
        var before = Snapshot(store.DebugProfilePath);
        _ = store.PrepareDebug("beach-start");
        AssertEqual(before, Snapshot(store.DebugProfilePath), "Existing debug profile");
    }

    private static string Snapshot(string folder) => string.Join('\n',
        Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(path => Directory.Exists(path) ? path
                : $"{path} {File.GetLastWriteTimeUtc(path).Ticks} {Convert.ToHexString(File.ReadAllBytes(path))}"));

    private static void TestDebugLeavesEditionProfilesAlone(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        CreateValidSyntheticRoot(root);
        var store = new EditionStore(root);
        _ = store.PrepareDebug("ogre-race");
        var editions = Enum.GetValues<Edition>();
        var jak1 = editions.Where(edition => edition.Game() == GameTitle.Jak1).ToArray();
        AssertTrue(jak1.ToHashSet().SetEquals([Edition.Faithful, Edition.Reimagined]),
            "Only Faithful and Reimagined are Jak 1 campaign editions.");
        var profiles = editions.Select(store.ProfilePath).ToArray();
        AssertEqual(profiles.Length, profiles.Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            "Each campaign edition needs a separate profile");
        foreach (var edition in editions)
            AssertTrue(!Directory.Exists(store.ProfilePath(edition)), $"Debug Mode must not create the {edition} profile.");

        // This fixture has only Jak 1 installed. Give every campaign a save to protect.
        foreach (var edition in jak1)
            _ = store.Prepare(edition);
        foreach (var edition in editions)
        {
            var save = Path.Combine(store.ProfilePath(edition), "OpenGOAL", edition.Game().Id(), "saves", "save.bin");
            WriteUtf8NoBom(save, $"synthetic {edition} save");
        }
        string Editions() => string.Join('\n', profiles.Select(Snapshot));
        var before = Editions();
        _ = store.PrepareDebug("finalboss-fight");
        AssertEqual(before, Editions(), "Edition profiles after a debug launch");

        var debug = Snapshot(store.DebugProfilePath);
        foreach (var edition in jak1)
        {
            var args = store.Prepare(edition).ArgumentList;
            AssertTrue(!args.Contains("--rejak-debug") && !args.Contains("-debug"), $"{edition} must start the normal game.");
            ValidateLaunchArguments(args, root, store.ProfilePath(edition), edition);
        }
        AssertEqual(debug, Snapshot(store.DebugProfilePath), "Debug profile after normal launches");
    }

    private static void TestDebugRejectsUnknownCheckpoints(string caseDir)
    {
        string root = Path.Combine(caseDir, "proj");
        CreateValidSyntheticRoot(root);
        var store = new EditionStore(root);
        foreach (string? id in new[]
                 {
                     null, "", " ", "beach", "Beach-Start", "BEACH-START", " beach-start", "beach-start ", "beach-start\n",
                     "beach-start\0", "--", "-boot", "../beach-start", "be\u0430ch-start", "game-start", "village1-intro",
                     "village1-demo-convo", "intro-start", "demo-start", "title-start", "halfpipe", "test-zone-start",
                 })
            AssertThrows<ArgumentException>(() => store.PrepareDebug(id!), $"Checkpoint '{id}'");
        AssertTrue(!Directory.Exists(store.DebugProfilePath), "A rejected checkpoint must not create the profile.");
    }

    private static void TestDebugRejectsBlockedOrDamagedProfile(string caseDir)
    {
        AssertThrows<IOException>(() => new EditionStore(Path.Combine(caseDir, "missing")).PrepareDebug("beach-start"), "Missing root");

        int index = 0;
        EditionStore Fresh(string? omit = null)
        {
            string root = Path.Combine(caseDir, $"root-{++index}");
            CreateValidSyntheticRoot(root, omit);
            return new EditionStore(root);
        }

        var incomplete = Fresh(Path.Combine("out", "jak1", "iso", "GAME.CGO"));
        AssertThrows<FileNotFoundException>(() => incomplete.PrepareDebug("beach-start"), "Missing GAME.CGO");
        AssertTrue(!Directory.Exists(incomplete.DebugProfilePath), "Missing game files must not create the profile.");

        foreach (string blocked in new[]
                 {
                     "", "OpenGOAL", "OpenGOAL/jak1", "OpenGOAL/jak1/settings", "OpenGOAL/jak1/saves",
                 })
        {
            var store = Fresh();
            WriteUtf8NoBom(Path.TrimEndingDirectorySeparator(Path.Combine(store.DebugProfilePath, blocked)), "blocker");
            AssertThrows<IOException>(() => store.PrepareDebug("beach-start"), $"File blocking '{blocked}'");
        }

        foreach (var (name, content) in new[]
                 {
                     ("pc-settings.gc", "(settings"), ("input-settings.json", "{"), ("display-settings.json", "[]"),
                 })
        {
            var store = Fresh();
            WriteUtf8NoBom(DebugSettings(store, name), content);
            var before = Snapshot(store.DebugProfilePath);
            AssertThrows<InvalidDataException>(() => store.PrepareDebug("beach-start"), $"Damaged {name}");
            AssertEqual(before, Snapshot(store.DebugProfilePath), $"Profile with damaged {name}");
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool CreateHardLink(string link, string target, IntPtr reserved);

    private static void TestDebugRejectsHardLinkedSaves(string caseDir)
    {
        if (!OperatingSystem.IsWindows()) return;
        CreateValidSyntheticRoot(caseDir);
        var store = new EditionStore(caseDir);
        string original = Path.Combine(store.ProfilePath(Edition.Faithful), "save.bin");
        WriteUtf8NoBom(original, "keep");
        string link = Path.Combine(store.DebugProfilePath, "OpenGOAL/jak1/saves/slot.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        AssertTrue(CreateHardLink(link, original, IntPtr.Zero), "Create synthetic hard link");

        AssertThrows<IOException>(() => store.PrepareDebug("darkcave-start"), "Hard-linked debug save");
        AssertTrue(!File.Exists(DebugSettings(store)), "Check hard links before seeding a profile.");
        AssertEqual("keep", File.ReadAllText(original), "Original save");
    }

    private static void TestDebugRejectsLinks(string caseDir)
    {
        int index = 0;
        foreach (string linked in new[]
                 {
                     "", "OpenGOAL", "OpenGOAL/jak1", "OpenGOAL/jak1/settings", "OpenGOAL/jak1/saves",
                     "OpenGOAL/jak1/saves/nested", "OpenGOAL/jak1/other",
                 })
        foreach (bool dangling in new[] { false, true })
        {
            string root = Path.Combine(caseDir, $"root-{++index}");
            CreateValidSyntheticRoot(root);
            var store = new EditionStore(root);
            string target = Path.Combine(root, ".rejak-player");
            if (!dangling) WriteUtf8NoBom(Path.Combine(target, "keep.bin"), "synthetic save");
            string link = Path.TrimEndingDirectorySeparator(Path.Combine(store.DebugProfilePath, linked));
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            CreateJunction(link, target);

            AssertThrows<IOException>(() => store.PrepareDebug("beach-start"), $"Junction at '{linked}', dangling {dangling}");
            AssertEqual(dangling ? 0 : 1, Directory.Exists(target) ? Directory.GetFileSystemEntries(target).Length : 0,
                $"Entries behind the junction at '{linked}'");
            AssertTrue(!File.Exists(DebugSettings(store)), "Nothing may be written through a junction.");
        }
    }

    // Junctions need no special Windows rights, unlike symbolic links.
    private static void CreateJunction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (string argument in new[] { "/d", "/c", "mklink", "/J", Path.GetFullPath(link), Path.GetFullPath(target) })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        AssertTrue(process.ExitCode == 0 && new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint),
            $"Could not create the test junction at '{link}'.");
    }

    private static void ValidateLaunchArguments(
        IList<string> args,
        string expectedRoot,
        string expectedProfile,
        Edition edition)
    {
        int sepIdx = args.IndexOf("--");
        AssertTrue(sepIdx >= 0, $"Prepare({edition}) ArgumentList must contain '--' separator. Args: [{string.Join(", ", args)}]");

        var before = args.Take(sepIdx).ToList();
        var after = args.Skip(sepIdx + 1).ToList();

        AssertEqual(edition == Edition.Reimagined, before.Remove("--reimagined-terrain"),
            "Only Reimagined opts into terrain detail");
        // Parse paired options before '--' without assuming their relative order.
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < before.Count; i++)
        {
            string flag = before[i];
            if (flag is "--game" or "-g" or "--proj-path" or "--config-path")
            {
                AssertTrue(i + 1 < before.Count, $"Option '{flag}' is missing its value.");
                AssertTrue(!options.ContainsKey(flag), $"Duplicate option '{flag}' in ArgumentList.");
                options[flag] = before[++i];
            }
            else
            {
                throw new CheckFailureException(
                    $"Unexpected launcher flag '{flag}' before '--' for {edition}. Args: [{string.Join(", ", args)}]");
            }
        }

        AssertTrue(options.TryGetValue("--game", out string? gameVal) && gameVal == "jak1",
            $"Expected '--game jak1' in ArgumentList for {edition}. Args: [{string.Join(", ", args)}]");

        AssertTrue(options.TryGetValue("--proj-path", out string? projVal),
            $"Missing '--proj-path' in ArgumentList for {edition}.");
        AssertTrue(Path.IsPathFullyQualified(projVal!),
            $"'--proj-path' must be absolute, got '{projVal}'.");
        AssertPathsEqual(expectedRoot, projVal!, $"Prepare({edition}) --proj-path");

        AssertTrue(options.TryGetValue("--config-path", out string? configVal),
            $"Missing '--config-path' in ArgumentList for {edition}.");
        AssertTrue(Path.IsPathFullyQualified(configVal!),
            $"'--config-path' must be absolute, got '{configVal}'.");
        AssertPathsEqual(expectedProfile, configVal!, $"Prepare({edition}) --config-path");

        string[] expectedGame = edition == Edition.Reimagined
            ? ["-boot", "-fakeiso", "-reimagined"]
            : ["-boot", "-fakeiso"];
        AssertTrue(after.SequenceEqual(expectedGame),
            $"Unexpected {edition} game arguments after '--' [{string.Join(", ", after)}].");
    }

    private static List<SExpr> ValidateGoalSettingsFile(
        string filePath,
        bool allowUnknownKeys,
        EditionSettings expectedSettings,
        bool requireAllManagedKeysPresent)
    {
        byte[] rawBytes = File.ReadAllBytes(filePath);
        AssertTrue(rawBytes.Length > 0, $"'{filePath}' is empty.");

        // OpenGOAL's pckernel-common.gc reads byte 0 after ASCII whitespace and expects '(' (0x28).
        // A UTF-8 BOM (EF BB BF) causes read-from-file to fail and reset all settings!
        AssertTrue(!(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF),
            $"'{filePath}' has a UTF-8 BOM, which breaks OpenGOAL's with-settings-scope parser.");

        string text = Encoding.UTF8.GetString(rawBytes);

        // OpenGOAL's pc-settings.gc reader does NOT skip ';' Lisp comments.
        AssertTrue(!text.Contains(';'),
            $"'{filePath}' contains ';' comment characters, which OpenGOAL's pc-settings.gc reader cannot parse.");

        List<SExpr> roots = ParseSExpressions(text, filePath);
        AssertEqual(1, roots.Count, $"'{filePath}' must contain exactly one top-level (settings ...) s-expression.");

        SExpr root = roots[0];
        AssertTrue(root.IsList && root.Items!.Count >= 2,
            $"'{filePath}' root must be a list starting with (settings <version> ...).");
        AssertEqual("settings", root.Items![0].Atom, $"'{filePath}' root head must be 'settings'.");

        string? versionToken = root.Items[1].Atom;
        AssertTrue(TryParseGoalInt64(versionToken ?? "", out long version),
            $"'{filePath}' has invalid GOAL integer version token '{versionToken}'.");

        long major = (version >> 48) & 0xFFFF;
        long minor = (version >> 32) & 0xFFFF;
        AssertTrue(major == 1 && minor == 10,
            $"'{filePath}' PC_KERNEL_VERSION major.minor must be 1.10 (got {major}.{minor} from '{versionToken}').");

        List<SExpr> entries = root.Items.Skip(2).ToList();
        var keyCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var entryByKey = new Dictionary<string, SExpr>(StringComparer.Ordinal);

        foreach (SExpr entry in entries)
        {
            AssertTrue(entry.IsList && entry.Items!.Count >= 1 && entry.Items[0].Atom is not null,
                $"'{filePath}' contains malformed setting entry '{entry}'.");
            string key = entry.Items![0].Atom!;
            keyCounts[key] = keyCounts.GetValueOrDefault(key) + 1;
            entryByKey[key] = entry;

            if (!allowUnknownKeys)
            {
                AssertTrue(KnownJak1SettingsKeys.Contains(key),
                    $"'{filePath}' contains key '{key}' which is NOT recognized by Jak 1 handle-input-settings (OpenGOAL will abort loading the entire file).");
            }
        }

        foreach (string managedKey in ManagedKeys)
        {
            if (keyCounts.TryGetValue(managedKey, out int count))
            {
                AssertEqual(1, count, $"Managed key '{managedKey}' appears {count} times in '{filePath}' (expected 1).");
            }
            else if (requireAllManagedKeysPresent)
            {
                throw new CheckFailureException($"Managed key '{managedKey}' is missing from '{filePath}'.");
            }
        }

        if (entryByKey.TryGetValue("fps", out SExpr? fpsEntry))
        {
            string tok = RequireSingleAtomArg(fpsEntry, "fps", filePath);
            AssertTrue(TryParseGoalInt64(tok, out long fpsVal), $"Invalid GOAL int for fps: '{tok}'.");
            AssertEqual(expectedSettings.Fps, (int)fpsVal, "pc-settings.gc (fps ...)");
        }

        if (entryByKey.TryGetValue("msaa", out SExpr? msaaEntry))
        {
            string tok = RequireSingleAtomArg(msaaEntry, "msaa", filePath);
            AssertTrue(TryParseGoalInt64(tok, out long msaaVal), $"Invalid GOAL int for msaa: '{tok}'.");
            AssertEqual(expectedSettings.Msaa, (int)msaaVal, "pc-settings.gc (msaa ...)");
            AssertTrue(IsPowerOfTwo((int)msaaVal), $"pc-settings.gc (msaa {msaaVal}) must be a power of 2.");
        }

        if (entryByKey.TryGetValue("stick-deadzone", out SExpr? dzEntry))
        {
            string tok = RequireSingleAtomArg(dzEntry, "stick-deadzone", filePath);
            AssertTrue(GoalFloatRegex.IsMatch(tok),
                $"stick-deadzone token '{tok}' is not valid for OpenGOAL string->float (must be plain invariant decimal without commas or exponent).");
            float dzVal = float.Parse(tok, CultureInfo.InvariantCulture);
            AssertFloatNear(expectedSettings.Deadzone, dzVal, 0.001f, "pc-settings.gc (stick-deadzone ...)");
        }

        if (entryByKey.TryGetValue("subtitles?", out SExpr? subEntry))
        {
            bool subVal = ParseGoalBool(RequireSingleAtomArg(subEntry, "subtitles?", filePath), "subtitles?", filePath);
            AssertEqual(expectedSettings.Subtitles, subVal, "pc-settings.gc (subtitles? ...)");
        }

        if (entryByKey.TryGetValue("third-camera-h-inverted?", out SExpr? camEntry))
        {
            bool camVal = ParseGoalBool(
                RequireSingleAtomArg(camEntry, "third-camera-h-inverted?", filePath),
                "third-camera-h-inverted?",
                filePath);
            AssertEqual(expectedSettings.InvertCameraX, camVal, "pc-settings.gc (third-camera-h-inverted? ...)");
        }

        bool smooth = entryByKey.TryGetValue("smooth-movement?", out SExpr? smoothEntry)
            && ParseGoalBool(RequireSingleAtomArg(smoothEntry, "smooth-movement?", filePath), "smooth-movement?", filePath);
        AssertEqual(expectedSettings.SmoothMovement, smooth, "pc-settings.gc (smooth-movement? ...)");
        if (entryByKey.TryGetValue("color-saturation", out SExpr? saturationEntry))
        {
            var token = RequireSingleAtomArg(saturationEntry, "color-saturation", filePath);
            AssertTrue(TryParseGoalInt64(token, out long percent), "Saturation must be an integer");
            AssertEqual(expectedSettings.Saturation, (int)percent, "Saturation token");
        }
        else AssertEqual(100, expectedSettings.Saturation, "Missing non-default saturation");

        if (entryByKey.TryGetValue("vsync", out SExpr? vsyncEntry))
        {
            bool vsyncVal = ParseGoalBool(RequireSingleAtomArg(vsyncEntry, "vsync", filePath), "vsync", filePath);
            AssertEqual(expectedSettings.VSync, vsyncVal, "pc-settings.gc (vsync ...)");
        }

        return entries;
    }

    private static string RequireSingleAtomArg(SExpr entry, string key, string filePath)
    {
        AssertTrue(entry.Items is not null && entry.Items.Count == 2 && entry.Items[1].Atom is not null,
            $"Key '{key}' in '{filePath}' must have exactly one scalar value, got '{entry}'.");
        return entry.Items![1].Atom!;
    }

    private static bool ParseGoalBool(string token, string key, string filePath)
    {
        return token switch
        {
            "#t" => true,
            "#f" => false,
            _ => throw new CheckFailureException(
                $"Key '{key}' in '{filePath}' must be GOAL boolean '#t' or '#f', got '{token}'."),
        };
    }

    private static bool TryParseGoalInt64(string token, out long value)
    {
        value = 0;
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        if (token.StartsWith("#x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(token.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
        }

        if (token.StartsWith("#b", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                value = Convert.ToInt64(token[2..], 2);
                return true;
            }
            catch
            {
                return false;
            }
        }

        return long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static void CreateValidSyntheticRoot(string rootPath, string? omit = null)
    {
        // Mirrors the runtime executable and extracted Jak 1 assets checked by ReJak.exe.
        string[] requiredFiles =
        [
            Path.Combine("out", "build", "Release", "bin", "ReJak.exe"),
            Path.Combine("out", "build", "Release", "bin", "SDL3.dll"),
            Path.Combine("out", "build", "Release", "bin", "avcodec-63.dll"),
            Path.Combine("out", "build", "Release", "bin", "avformat-63.dll"),
            Path.Combine("out", "build", "Release", "bin", "avutil-61.dll"),
            Path.Combine("out", "build", "Release", "bin", "common.dll"),
            Path.Combine("out", "build", "Release", "bin", "discord-rpc.dll"),
            Path.Combine("out", "build", "Release", "bin", "fmt.dll"),
            Path.Combine("out", "build", "Release", "bin", "imgui.dll"),
            Path.Combine("out", "build", "Release", "bin", "libcurl.dll"),
            Path.Combine("out", "build", "Release", "bin", "libtinyfiledialogs.dll"),
            Path.Combine("out", "build", "Release", "bin", "lzokay.dll"),
            Path.Combine("out", "build", "Release", "bin", "mman.dll"),
            Path.Combine("out", "build", "Release", "bin", "replxx.dll"),
            Path.Combine("out", "build", "Release", "bin", "sqlite3.dll"),
            Path.Combine("out", "build", "Release", "bin", "stb_image.dll"),
            Path.Combine("out", "build", "Release", "bin", "tree-sitter.dll"),
            Path.Combine("out", "jak1", "iso", "KERNEL.CGO"),
            Path.Combine("out", "jak1", "iso", "GAME.CGO"),
            Path.Combine("out", "jak1", "iso", "TIT.DGO"),
            Path.Combine("out", "jak1", "iso", "INT.DGO"),
            Path.Combine("out", "jak1", "iso", "VI1.DGO"),
            Path.Combine("out", "jak1", "iso", "MIS.DGO"),
            Path.Combine("out", "jak1", "iso", "TRA.DGO"),
            Path.Combine("out", "jak1", "iso", "TRA.VIS"),
            Path.Combine("out", "jak1", "iso", "VAGDIR.AYB"),
            Path.Combine("out", "jak1", "iso", "VAGWAD.ENG"),
            Path.Combine("out", "jak1", "fr3", "GAME.fr3"),
            Path.Combine("out", "jak1", "fr3", "title.fr3"),
            Path.Combine("out", "jak1", "fr3", "intro.fr3"),
            Path.Combine("out", "jak1", "fr3", "village1.fr3"),
            Path.Combine("out", "jak1", "fr3", "misty.fr3"),
            Path.Combine("out", "jak1", "fr3", "training.fr3"),
            Path.Combine("game", "graphics", "opengl_renderer", "shaders", "collision.frag"),
            Path.Combine("game", "assets", "jak1", "rejak.png"),
        ];

        byte[] dummyPayload = Encoding.ASCII.GetBytes("synthetic-non-empty-test-asset\n");
        foreach (string rel in requiredFiles)
        {
            if (omit is null || (rel != omit && !rel.StartsWith(omit + Path.DirectorySeparatorChar)))
                WriteBytes(Path.Combine(rootPath, rel), dummyPayload);
        }
    }

    private static string SettingsFilePath(EditionStore store, Edition edition) =>
        Path.Combine(store.ProfilePath(edition), "OpenGOAL", "jak1", "settings", "pc-settings.gc");

    private static string JsonFilePath(EditionStore store, Edition edition, string name) =>
        Path.Combine(Path.GetDirectoryName(SettingsFilePath(store, edition))!, name);

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "CMakeLists.txt")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "goal_src")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }

        return Environment.CurrentDirectory;
    }

    private static void WriteUtf8NoBom(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void WriteBytes(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static void AssertReasonableSettings(EditionSettings settings, string context)
    {
        AssertTrue(settings is not null, $"{context}: settings must not be null.");
        AssertTrue(settings!.Fps is >= 30 and <= 240,
            $"{context}: Fps={settings.Fps} is outside reasonable range [30, 240].");
        AssertTrue(settings.Msaa is 1 or 2 or 4 or 8 or 16,
            $"{context}: Msaa={settings.Msaa} must be a valid Jak 1 power-of-two sample count (1, 2, 4, 8, or 16).");
        AssertTrue(!float.IsNaN(settings.Deadzone) && !float.IsInfinity(settings.Deadzone) &&
                   settings.Deadzone is >= 0.0f and <= 1.0f,
            $"{context}: Deadzone={settings.Deadzone} must be finite and within [0.0, 1.0].");
    }

    private static void AssertSettingsEqual(EditionSettings expected, EditionSettings actual, string context)
    {
        AssertEqual(expected.Fps, actual.Fps, $"{context} Fps");
        AssertEqual(expected.Msaa, actual.Msaa, $"{context} Msaa");
        AssertFloatNear(expected.Deadzone, actual.Deadzone, 0.001f, $"{context} Deadzone");
        AssertEqual(expected.Subtitles, actual.Subtitles, $"{context} Subtitles");
        AssertEqual(expected.InvertCameraX, actual.InvertCameraX, $"{context} InvertCameraX");
        AssertEqual(expected.CameraDistance, actual.CameraDistance, $"{context} CameraDistance");
        AssertEqual(expected.Saturation, actual.Saturation, $"{context} Saturation");
        AssertEqual(expected.SmoothMovement, actual.SmoothMovement, $"{context} SmoothMovement");
        AssertEqual(expected.VSync, actual.VSync, $"{context} VSync");
    }

    private static void AssertHasEntry(List<SExpr> entries, string key, string[] expectedArgs)
    {
        SExpr? match = entries.FirstOrDefault(e => e.IsList && e.HeadAtom == key);
        AssertTrue(match is not null, $"Expected preserved setting '({key} ...)' was missing.");
        List<string?> actualArgs = match!.Items!.Skip(1).Select(x => x.Atom).ToList();
        AssertEqual(expectedArgs.Length, actualArgs.Count,
            $"Preserved setting '{key}' argument count mismatch (got '{match}').");
        for (int i = 0; i < expectedArgs.Length; i++)
        {
            AssertEqual(expectedArgs[i], actualArgs[i], $"Preserved setting '{key}' arg[{i}]");
        }
    }

    private static void AssertHasEntryPrefix(List<SExpr> entries, string key)
    {
        SExpr? match = entries.FirstOrDefault(e => e.IsList && e.HeadAtom == key);
        AssertTrue(match is not null && match.Items!.Count >= 2,
            $"Expected preserved setting '({key} ...)' was missing.");
    }

    private static T AssertThrows<T>(Action action, string context) where T : Exception
    {
        try
        {
            action();
        }
        catch (T ex)
        {
            return ex;
        }
        throw new CheckFailureException($"{context} was expected to throw {typeof(T).Name}, but succeeded.");
    }

    private static void AssertThrows(Action action, string context)
    {
        try
        {
            action();
        }
        catch (NullReferenceException ex)
        {
            throw new CheckFailureException($"{context} threw NullReferenceException instead of a controlled error: {ex.Message}");
        }
        catch (Exception)
        {
            return;
        }

        throw new CheckFailureException($"{context} was expected to throw an exception, but succeeded.");
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition)
        {
            throw new CheckFailureException(message);
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string context)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new CheckFailureException($"{context}: expected '{expected}', got '{actual}'.");
        }
    }

    private static void AssertFloatNear(float expected, float actual, float tolerance, string context)
    {
        if (float.IsNaN(actual) || float.IsInfinity(actual) || MathF.Abs(expected - actual) > tolerance)
        {
            throw new CheckFailureException($"{context}: expected {expected} (+/- {tolerance}), got {actual}.");
        }
    }

    private static void AssertBytesEqual(byte[] expected, byte[] actual, string context)
    {
        if (!expected.AsSpan().SequenceEqual(actual))
        {
            throw new CheckFailureException($"{context}: file contents changed ({expected.Length} bytes vs {actual.Length} bytes).");
        }
    }

    private static void AssertPathsEqual(string expected, string actual, string context)
    {
        if (!PathsEqual(expected, actual))
        {
            throw new CheckFailureException($"{context}: expected path '{NormalizePath(expected)}', got '{NormalizePath(actual)}'.");
        }
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(NormalizePath(a), NormalizePath(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string NormalizePath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;

    // Minimal GOAL S-expression parser matching pckernel-common.gc whitespace/bracket rules.
    private sealed class SExpr
    {
        public string? Atom { get; }
        public List<SExpr>? Items { get; }
        public bool IsList => Items is not null;
        public string? HeadAtom => Items is { Count: > 0 } ? Items[0].Atom : null;

        public SExpr(string atom) => Atom = atom;
        public SExpr(List<SExpr> items) => Items = items;

        public override string ToString() =>
            Atom ?? "(" + string.Join(" ", Items!.Select(i => i.ToString())) + ")";
    }

    private static List<SExpr> ParseSExpressions(string text, string filePath)
    {
        var result = new List<SExpr>();
        int pos = 0;
        while (true)
        {
            SkipAsciiWhitespace(text, ref pos);
            if (pos >= text.Length)
            {
                break;
            }

            result.Add(ParseOne(text, ref pos, filePath));
        }

        return result;
    }

    private static SExpr ParseOne(string text, ref int pos, string filePath)
    {
        SkipAsciiWhitespace(text, ref pos);
        if (pos >= text.Length)
        {
            throw new CheckFailureException($"Unexpected EOF in '{filePath}'.");
        }

        char c = text[pos];
        if (c == '(')
        {
            pos++;
            var list = new List<SExpr>();
            while (true)
            {
                SkipAsciiWhitespace(text, ref pos);
                if (pos >= text.Length)
                {
                    throw new CheckFailureException($"Unclosed '(' in '{filePath}'.");
                }

                if (text[pos] == ')')
                {
                    pos++;
                    return new SExpr(list);
                }

                list.Add(ParseOne(text, ref pos, filePath));
            }
        }

        if (c == ')')
        {
            throw new CheckFailureException($"Unexpected ')' at offset {pos} in '{filePath}'.");
        }

        int start = pos;
        while (pos < text.Length && !IsGoalDelimiter(text[pos]))
        {
            pos++;
        }

        return new SExpr(text[start..pos]);
    }

    private static void SkipAsciiWhitespace(string text, ref int pos)
    {
        while (pos < text.Length && IsGoalAsciiWhitespace(text[pos]))
        {
            pos++;
        }
    }

    private static bool IsGoalAsciiWhitespace(char c) => c is ' ' or '\t' or '\r' or '\n';

    private static bool IsGoalDelimiter(char c) => IsGoalAsciiWhitespace(c) || c is '(' or ')';
}
