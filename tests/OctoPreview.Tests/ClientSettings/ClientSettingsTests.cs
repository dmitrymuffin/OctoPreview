using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OctoPreview.ClientSettings;
using OctoPreview.Config;
using Xunit;
using Xunit.Abstractions;

namespace OctoPreview.Tests.ClientSettings;

/// <summary>
/// Streams built by hand in the game's own serialisation, small enough to read
/// in a test: a header, a dictionary of sections, and the shared-object table.
/// </summary>
internal static class Stream
{
    public static byte[] Str(string s) => new byte[] { 0x13, (byte)s.Length }.Concat(Encoding.Latin1.GetBytes(s)).ToArray();

    public static byte[] Int(int n) => new byte[] { 0x04 }.Concat(BitConverter.GetBytes(n)).ToArray();

    public static byte[] Dict(params (byte[] Value, byte[] Key)[] pairs)
    {
        var bytes = new List<byte> { 0x16, (byte)pairs.Length };
        foreach (var (value, key) in pairs) { bytes.AddRange(value); bytes.AddRange(key); }
        return bytes.ToArray();
    }

    /// <summary>A setting as the client stores one: when it was set, and what it is.</summary>
    public static byte[] Stamped(byte[] value) => new byte[] { 0x2C }.Concat(Int(1)).Concat(value).ToArray();

    public static byte[] File(byte[] root, params uint[] table)
    {
        var bytes = new List<byte> { 0x7E };
        bytes.AddRange(BitConverter.GetBytes((uint)table.Length));
        bytes.AddRange(root);
        foreach (var slot in table) bytes.AddRange(BitConverter.GetBytes(slot));
        return bytes.ToArray();
    }

    /// <summary>A whole, valid settings file with one window remembered per name given.</summary>
    public static byte[] Character(params string[] windows) => File(Dict(
        (Dict((Stamped(Dict(windows.Select(w => (Int(0), Str(w))).ToArray())), Str("windowSizesAndPositions_1"))), Str("windows")),
        (Dict(), Str("ui"))));
}

public sealed class BlueMarshalTests
{
    [Fact]
    public void ASettingsFileIsReadAsItsSections()
    {
        var sections = BlueMarshal.Sections(Stream.Character("overview", "market", "drones"));

        Assert.Equal(new[] { "windows", "ui" }, sections.Select(s => s.Name));
        Assert.Equal(3, sections[0].Count("windowSizesAndPositions_1"));
        Assert.Equal(1, sections[0].Items);
        Assert.Equal(0, sections[1].Items);
    }

    [Fact]
    public void ASectionNamedThroughASharedStringIsStillNamed()
    {
        // The overview section of a real account file is keyed this way: the
        // word was already in the stream once, so the key is a reference to it.
        var saved = new byte[] { 0x13 | 0x40, 8 }.Concat(Encoding.Latin1.GetBytes("overview")).ToArray();
        var root = Stream.Dict(
            (saved, Stream.Str("first")),
            (Stream.Dict(), new byte[] { 0x1B, 0x01 }));

        var sections = BlueMarshal.Sections(Stream.File(root, 1));

        Assert.Equal("overview", sections[1].Name);
    }

    [Fact]
    public void AFileCutShortIsNotASettingsFile()
    {
        var whole = Stream.Character("overview");
        Assert.Null(BlueMarshal.Problem(whole));
        Assert.NotNull(BlueMarshal.Problem(whole[..^3]));
    }

    [Fact]
    public void AFileWithSomethingAfterItsSectionsIsNotWhole()
    {
        var padded = Stream.Character("overview").Concat(new byte[] { 0, 0 }).ToArray();
        Assert.NotNull(BlueMarshal.Problem(padded));
    }

    /// <summary>
    /// The field check: every settings file under a real game folder must read
    /// as whole. Runs only when OCTOPREVIEW_REAL_SETTINGS names that folder -
    /// a build machine has no game on it.
    /// </summary>
    [Fact]
    public void EveryRealSettingsFileReadsAsWhole()
    {
        var root = Environment.GetEnvironmentVariable("OCTOPREVIEW_REAL_SETTINGS");
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;

        var files = SettingsCatalog.Find(root).SelectMany(p => p.Characters.Concat(p.Accounts)).ToList();
        Assert.NotEmpty(files);

        var broken = files
            .Select(f => (f.Path, Problem: BlueMarshal.Problem(File.ReadAllBytes(f.Path))))
            .Where(f => f.Problem is not null)
            .Select(f => Path.GetFileName(f.Path) + ": " + f.Problem)
            .ToList();

        Assert.True(broken.Count == 0, $"{broken.Count} of {files.Count}: " + string.Join("; ", broken.Take(5)));

        // And the numbers the tab shows come out of a real account file.
        var account = files.First(f => !f.IsCharacter && f.Size > 50_000);
        var sections = BlueMarshal.Sections(File.ReadAllBytes(account.Path));
        Assert.Contains(sections, s => s.Name == "overview" && s.Count("overviewProfilePresets") > 0);
        Assert.Contains(sections, s => s.Name == "cmd");
    }

    [Fact]
    public void SomethingElseEntirelyIsNotASettingsFile()
    {
        Assert.NotNull(BlueMarshal.Problem(Encoding.UTF8.GetBytes("clusterMode=LOCAL\nport=26000\n")));
        Assert.NotNull(BlueMarshal.Problem(Array.Empty<byte>()));
    }
}

/// <summary>A game settings tree in a temporary folder, thrown away after the test.</summary>
public sealed class Desk : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "octo-settings-" + Guid.NewGuid().ToString("N"));
    public string Profile { get; }
    public string Backups { get; }

    public Desk()
    {
        Profile = Path.Combine(Root, "c_ccp_eve_tq_tranquility", "settings_Default");
        Backups = Path.Combine(Root, "..", Path.GetFileName(Root) + "-backups");
        Directory.CreateDirectory(Profile);
    }

    public string Put(string name, byte[] bytes, DateTime? modified = null)
    {
        var path = Path.Combine(Profile, name);
        File.WriteAllBytes(path, bytes);
        if (modified is { } when) File.SetLastWriteTime(path, when);
        return path;
    }

    public SettingsProfile Found() => SettingsCatalog.Find(Root).Single();

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch { }
        try { Directory.Delete(Backups, recursive: true); } catch { }
    }
}

/// <summary>
/// "Done" is something seen: after a transfer every file is read back and held
/// against its source.
/// </summary>
public sealed class TransferCheckTests
{
    [Fact]
    public void AfterATransferEveryTargetIsTheSourceAndAFileChangedSinceIsNamed()
    {
        using var desk = new Desk();
        desk.Put("core_char_1.dat", Stream.Character("reference", "windows"));
        desk.Put("core_char_2.dat", Stream.Character("two"));
        desk.Put("core_char_3.dat", Stream.Character("three"));

        var found = desk.Found();
        SettingsFile Pilot(long id) => found.Characters.Single(c => c.Id == id);
        var steps = SettingsTransfer.Plan(Pilot(1), new[] { Pilot(2), Pilot(3) }, null, Array.Empty<SettingsFile>());

        Assert.Equal(2, SettingsTransfer.Unlike(steps).Count);              // before: neither is the reference

        var result = SettingsTransfer.Apply(steps, desk.Root, desk.Backups, () => 0);
        Assert.True(result.Ok);
        Assert.Empty(SettingsTransfer.Unlike(steps));                        // after: both are

        // A client that wrote its file in the next second is caught, by name.
        desk.Put("core_char_3.dat", Stream.Character("written again by the game"));
        Assert.Equal(3, SettingsTransfer.Unlike(steps).Single().Target.Id);
    }

    [Fact]
    public void TwoFilesAreTheSameOnlyByteForByte()
    {
        using var desk = new Desk();
        var a = desk.Put("core_char_1.dat", Stream.Character("x"));
        var b = desk.Put("core_char_2.dat", Stream.Character("x"));
        var c = desk.Put("core_char_3.dat", Stream.Character("y"));

        Assert.True(SettingsTransfer.SameContent(a, b));
        Assert.False(SettingsTransfer.SameContent(a, c));
        Assert.False(SettingsTransfer.SameContent(a, Path.Combine(desk.Profile, "core_char_4.dat")));
    }
}

public sealed class SettingsCatalogTests
{
    [Fact]
    public void CharactersAndAccountsAreFoundAndNothingElseIs()
    {
        using var desk = new Desk();
        desk.Put("core_char_90000024.dat", Stream.Character("a"));
        desk.Put("core_user_80000024.dat", Stream.Character("a"));
        desk.Put("core_char__.dat", Stream.Character());          // nobody logged in
        desk.Put("core_char_('char',", new byte[] { 1, 2, 3 });   // a stray the game left on the owner's disk
        desk.Put("prefs.ini", Encoding.UTF8.GetBytes("port=26000"));

        var profile = desk.Found();

        Assert.Equal("c_ccp_eve_tq_tranquility", profile.Installation);
        Assert.Equal("Default", profile.Name);
        Assert.Equal(90000024, profile.Characters.Single().Id);
        Assert.Equal(80000024, profile.Accounts.Single().Id);
    }
}

public sealed class CharacterNamesTests
{
    [Fact]
    public void ANameIsReadOffTheNewestLogOfThatPilot()
    {
        var root = Path.Combine(Path.GetTempPath(), "octo-names-" + Guid.NewGuid().ToString("N"));
        var game = Path.Combine(root, "Gamelogs");
        var chat = Path.Combine(root, "Chatlogs");
        Directory.CreateDirectory(game);
        Directory.CreateDirectory(chat);

        try
        {
            string Header(string who) =>
                "------------------------------------------------------------\r\n  Gamelog\r\n" +
                $"  Listener: {who}\r\n  Session Started: 2026.09.30 14:17:49\r\n";

            var older = Path.Combine(game, "20260101_101010_90000024.txt");
            File.WriteAllText(older, Header("Old Name"));
            File.SetLastWriteTimeUtc(older, new DateTime(2026, 1, 1));

            var newer = Path.Combine(game, "20260930_141749_90000024.txt");
            File.WriteAllText(newer, Header("Fake Pilot 24"));
            File.SetLastWriteTimeUtc(newer, new DateTime(2026, 9, 30));

            File.WriteAllText(Path.Combine(game, "20260930_141725.txt"), Header("Nobody"));   // no id in the name

            // A pilot with chat logs only: UTF-16, as the game writes them.
            File.WriteAllText(Path.Combine(chat, "Local_20260930_141750_90000017.txt"),
                "\r\n\r\n  Channel ID:      local\r\n  Listener:        Fake Pilot 17\r\n", Encoding.Unicode);

            var names = CharacterNames.FromLogs(game, chat);

            Assert.Equal("Fake Pilot 24", names[90000024]);
            Assert.Equal("Fake Pilot 17", names[90000017]);
            Assert.Equal(2, names.Count);
            Assert.Equal("ID 42", CharacterNames.Label(42, names));

            // The same name on a character from the test server, one log, even the newest:
            // the name keeps the one with more logs - the one played.
            var twin = Path.Combine(game, "20261001_100929_149000006.txt");
            File.WriteAllText(twin, Header("Fake Pilot 24"));
            File.SetLastWriteTimeUtc(twin, new DateTime(2026, 10, 1));
            Assert.Equal(90000024, CharacterNames.IdsByName(game, chat)["fake pilot 24"]);

            // Played there more than here: then it is the one.
            for (var day = 2; day <= 3; day++)
            {
                var more = Path.Combine(game, $"2026100{day}_100929_149000006.txt");
                File.WriteAllText(more, Header("Fake Pilot 24"));
                File.SetLastWriteTimeUtc(more, new DateTime(2026, 10, day));
            }
            Assert.Equal(149000006, CharacterNames.IdsByName(game, chat)["Fake Pilot 24"]);

            // A log OneDrive keeps in the cloud is counted, never opened: the name comes from one on the disk.
            var cloud = Path.Combine(game, "20261005_100929_90000024.txt");
            File.WriteAllText(cloud, Header("Name In The Cloud"));
            File.SetLastWriteTimeUtc(cloud, new DateTime(2026, 10, 5));
            File.SetAttributes(cloud, FileAttributes.Offline);
            Assert.Equal("Fake Pilot 24", CharacterNames.FromLogs(game, chat)[90000024]);
            File.SetAttributes(cloud, FileAttributes.Normal);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }
}

public sealed class SettingsTransferTests
{
    private static readonly DateTime Now = new(2026, 9, 30, 22, 0, 0);

    private static (Desk Desk, SettingsProfile Profile) Three()
    {
        var desk = new Desk();
        desk.Put("core_char_1.dat", Stream.Character("reference", "layout"));
        desk.Put("core_char_2.dat", Stream.Character("two"));
        desk.Put("core_char_3.dat", Stream.Character("three"));
        desk.Put("core_user_10.dat", Stream.Character("overview", "keys"));
        desk.Put("core_user_20.dat", Stream.Character("other"));
        return (desk, desk.Found());
    }

    private static SettingsFile Char(SettingsProfile p, long id) => p.Characters.Single(c => c.Id == id);
    private static SettingsFile User(SettingsProfile p, long id) => p.Accounts.Single(a => a.Id == id);

    [Fact]
    public void ThePlanNeverCopiesAPilotOntoThemselves()
    {
        var (desk, p) = Three();
        using (desk)
        {
            var steps = SettingsTransfer.Plan(Char(p, 1), p.Characters, User(p, 10), p.Accounts);

            Assert.Equal(3, steps.Count);
            Assert.DoesNotContain(steps, s => s.Source.Path == s.Target.Path);
        }
    }

    [Fact]
    public void TheTargetsBecomeTheReferenceAndTheOldFilesAreKept()
    {
        var (desk, p) = Three();
        using (desk)
        {
            var reference = File.ReadAllBytes(Char(p, 1).Path);
            var before = File.ReadAllBytes(Char(p, 2).Path);
            var steps = SettingsTransfer.Plan(Char(p, 1), new[] { Char(p, 2), Char(p, 3) }, User(p, 10), new[] { User(p, 20) });

            var result = SettingsTransfer.Apply(steps, desk.Root, desk.Backups, () => 0, Now);

            Assert.True(result.Ok);
            Assert.Equal(3, result.Done);
            Assert.Equal(reference, File.ReadAllBytes(Char(p, 2).Path));
            Assert.Equal(reference, File.ReadAllBytes(Char(p, 3).Path));
            Assert.Equal(File.ReadAllBytes(User(p, 10).Path), File.ReadAllBytes(User(p, 20).Path));
            Assert.Empty(Directory.GetFiles(desk.Profile, "*tmp*"));

            using var zip = ZipFile.OpenRead(result.Backup!);
            var kept = zip.GetEntry("c_ccp_eve_tq_tranquility/settings_Default/core_char_2.dat")!;
            using var memory = new MemoryStream();
            using (var stream = kept.Open()) stream.CopyTo(memory);
            Assert.Equal(before, memory.ToArray());
            Assert.Equal(3, zip.Entries.Count);
        }
    }

    [Fact]
    public void NothingIsWrittenWhileAClientIsRunning()
    {
        var (desk, p) = Three();
        using (desk)
        {
            var before = File.ReadAllBytes(Char(p, 2).Path);
            var steps = SettingsTransfer.Plan(Char(p, 1), new[] { Char(p, 2) }, null, Array.Empty<SettingsFile>());

            var result = SettingsTransfer.Apply(steps, desk.Root, desk.Backups, () => 1, Now);

            Assert.Equal(TransferError.ClientsRunning, result.Error);
            Assert.Equal(before, File.ReadAllBytes(Char(p, 2).Path));
            Assert.False(Directory.Exists(desk.Backups));
        }
    }

    [Fact]
    public void ADamagedReferenceIsNotSpread()
    {
        var (desk, p) = Three();
        using (desk)
        {
            var whole = File.ReadAllBytes(Char(p, 1).Path);
            File.WriteAllBytes(Char(p, 1).Path, whole[..^2]);
            var before = File.ReadAllBytes(Char(p, 2).Path);
            var steps = SettingsTransfer.Plan(Char(p, 1), new[] { Char(p, 2) }, null, Array.Empty<SettingsFile>());

            var result = SettingsTransfer.Apply(steps, desk.Root, desk.Backups, () => 0, Now);

            Assert.Equal(TransferError.SourceUnreadable, result.Error);
            Assert.Equal(before, File.ReadAllBytes(Char(p, 2).Path));
        }
    }

    [Fact]
    public void ATargetOutsideTheGamesSettingsIsRefused()
    {
        var (desk, p) = Three();
        using (desk)
        {
            var stray = Path.Combine(Path.GetTempPath(), "core_char_777.dat");
            var steps = new[] { new CopyStep(Char(p, 1), new SettingsFile(777, stray, 0, Now, true)) };

            var result = SettingsTransfer.Apply(steps, desk.Root, desk.Backups, () => 0, Now);

            Assert.Equal(TransferError.OutsideRoot, result.Error);
            Assert.False(File.Exists(stray));
        }
    }

    [Fact]
    public void PuttingItBackRestoresWhatWasThereAndCanItselfBeUndone()
    {
        var (desk, p) = Three();
        using (desk)
        {
            var before = File.ReadAllBytes(Char(p, 2).Path);
            var steps = SettingsTransfer.Plan(Char(p, 1), new[] { Char(p, 2) }, null, Array.Empty<SettingsFile>());
            var applied = SettingsTransfer.Apply(steps, desk.Root, desk.Backups, () => 0, Now);
            var afterCopy = File.ReadAllBytes(Char(p, 2).Path);

            var restored = SettingsTransfer.Restore(applied.Backup!, desk.Root, desk.Backups, () => 0, Now.AddMinutes(1));

            Assert.True(restored.Ok);
            Assert.Equal(before, File.ReadAllBytes(Char(p, 2).Path));

            var undone = SettingsTransfer.Restore(restored.Backup!, desk.Root, desk.Backups, () => 0, Now.AddMinutes(2));
            Assert.True(undone.Ok);
            Assert.Equal(afterCopy, File.ReadAllBytes(Char(p, 2).Path));

            Assert.Equal(3, SettingsTransfer.Backups(desk.Backups).Count);
            Assert.Equal(undone.Backup, SettingsTransfer.Backups(desk.Backups)[0]);
        }
    }

    [Fact]
    public void ACopyThatWouldWriteOutsideTheSettingsIsNotPutBack()
    {
        var (desk, p) = Three();
        using (desk)
        {
            Directory.CreateDirectory(desk.Backups);
            var zipPath = Path.Combine(desk.Backups, "eve-settings-hostile.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                using var writer = new BinaryWriter(zip.CreateEntry("../../escaped/core_char_9.dat").Open());
                writer.Write(Stream.Character());
            }

            var result = SettingsTransfer.Restore(zipPath, desk.Root, desk.Backups, () => 0, Now);

            Assert.Equal(TransferError.OutsideRoot, result.Error);
        }
    }
}

/// <summary>
/// Which account a pilot is on is written nowhere; it is read off the clock -
/// a client that leaves saves its pilot and its account together - and pooled
/// across every profile there is.
/// </summary>
public sealed class AccountEvidenceTests
{
    private static readonly DateTime At = new(2026, 6, 22, 19, 41, 22);

    [Fact]
    public void EquidistantAccountFilesProvideNoEvidence()
    {
        using var desk = new Desk();
        desk.Put("core_char_1000.dat", Stream.Character(), At);
        desk.Put("core_user_500.dat", Stream.Character(), At.AddSeconds(-1));
        desk.Put("core_user_600.dat", Stream.Character(), At.AddSeconds(1));

        Assert.Empty(SettingsCatalog.Find(desk.Root).SelectMany(AccountEvidence.Pairs));
    }

    [Fact]
    public void PilotsSavedOneAfterAnotherAreEachPairedWithTheirOwnAccount()
    {
        // Six clients closed in a row, as on the owner's machine: every file
        // within seconds of every other, and still each pair is its own.
        using var desk = new Desk();
        for (var i = 0; i < 6; i++)
        {
            desk.Put($"core_char_{1000 + i}.dat", Stream.Character(), At.AddSeconds(3 * i));
            desk.Put($"core_user_{500 + i}.dat", Stream.Character(), At.AddSeconds(3 * i + 1));
        }

        var memory = new ClientSettingsMemory();
        Assert.True(AccountEvidence.Observe(memory, SettingsCatalog.Find(desk.Root)));

        for (var i = 0; i < 6; i++)
        {
            var answer = AccountEvidence.Resolve(memory, 1000 + i);
            Assert.Equal(500 + i, answer.Account);
            Assert.Equal(AccountSource.Learnt, answer.Source);
        }
    }

    [Fact]
    public void AFileCopiedInByHandLongAfterIsNotPairedWithAnything()
    {
        using var desk = new Desk();
        desk.Put("core_char_1000.dat", Stream.Character(), At);
        desk.Put("core_user_500.dat", Stream.Character(), At.AddSeconds(2));
        desk.Put("core_char_2000.dat", Stream.Character(), At.AddDays(30));
        desk.Put("core_user_600.dat", Stream.Character(), At.AddDays(-30));

        var memory = new ClientSettingsMemory();
        AccountEvidence.Observe(memory, SettingsCatalog.Find(desk.Root));

        Assert.Equal(500, AccountEvidence.Resolve(memory, 1000).Account);
        Assert.Equal(AccountSource.Unknown, AccountEvidence.Resolve(memory, 2000).Source);
    }

    [Fact]
    public void AProfileOfOnePilotAndOneAccountIsAWitnessWhateverTheClockSays()
    {
        using var desk = new Desk();
        desk.Put("core_char_1000.dat", Stream.Character(), At);
        desk.Put("core_user_500.dat", Stream.Character(), At.AddDays(-9));

        var memory = new ClientSettingsMemory();
        AccountEvidence.Observe(memory, SettingsCatalog.Find(desk.Root));

        var answer = AccountEvidence.Resolve(memory, 1000);
        Assert.Equal(500, answer.Account);
        Assert.Equal(3, answer.Times);
    }

    [Fact]
    public void LookingTwiceCountsOnceAndANewSaveCountsAgain()
    {
        using var desk = new Desk();
        desk.Put("core_char_1000.dat", Stream.Character(), At);
        desk.Put("core_user_500.dat", Stream.Character(), At.AddSeconds(1));
        desk.Put("core_user_600.dat", Stream.Character(), At.AddDays(-1));

        var memory = new ClientSettingsMemory();
        Assert.True(AccountEvidence.Observe(memory, SettingsCatalog.Find(desk.Root)));
        Assert.False(AccountEvidence.Observe(memory, SettingsCatalog.Find(desk.Root)));
        Assert.Equal(1, AccountEvidence.Resolve(memory, 1000).Times);

        // The client was run again and closed again.
        desk.Put("core_char_1000.dat", Stream.Character(), At.AddHours(5));
        desk.Put("core_user_500.dat", Stream.Character(), At.AddHours(5).AddSeconds(2));
        Assert.True(AccountEvidence.Observe(memory, SettingsCatalog.Find(desk.Root)));
        Assert.Equal(2, AccountEvidence.Resolve(memory, 1000).Times);
    }

    [Fact]
    public void ThePlayersWordOutranksTheClock()
    {
        var memory = new ClientSettingsMemory();
        memory.Sightings["1000"] = new() { ["500"] = 7 };
        memory.AccountOf["1000"] = "600";

        var answer = AccountEvidence.Resolve(memory, 1000);
        Assert.Equal(600, answer.Account);
        Assert.Equal(AccountSource.Said, answer.Source);
    }

    [Fact]
    public void APilotSeenAboutAsOftenWithTwoAccountsIsNotGuessed()
    {
        var memory = new ClientSettingsMemory();
        memory.Sightings["1000"] = new() { ["500"] = 3, ["600"] = 2 };
        Assert.Equal(AccountSource.Unknown, AccountEvidence.Resolve(memory, 1000).Source);

        memory.Sightings["1000"]["500"] = 4;
        Assert.Equal(500, AccountEvidence.Resolve(memory, 1000).Account);
    }

    /// <summary>
    /// A close the tool watched: one client's window went, and of all the
    /// files saved around then only its pilot's and one account's are paired -
    /// at a weight no amount of guessing from the clock reaches - and the save
    /// is not counted a second time as a guess.
    /// </summary>
    [Fact]
    public void AWatchedCloseNamesTheAccountOfThatPilotOnly()
    {
        using var desk = new Desk();
        desk.Put("core_char_1000.dat", Stream.Character(), At);
        desk.Put("core_user_500.dat", Stream.Character(), At.AddSeconds(1));
        desk.Put("core_char_2000.dat", Stream.Character(), At.AddSeconds(2));    // someone else's, not watched closing
        desk.Put("core_user_600.dat", Stream.Character(), At.AddSeconds(3));

        var memory = new ClientSettingsMemory();
        var profiles = SettingsCatalog.Find(desk.Root);
        Assert.True(AccountEvidence.ObserveClosed(memory, profiles, new[] { (1000L, At.AddSeconds(2)) }));
        AccountEvidence.Observe(memory, profiles);

        var answer = AccountEvidence.Resolve(memory, 1000);
        Assert.Equal(500, answer.Account);
        Assert.True(answer.Times >= 2);
        Assert.False(memory.Sightings.TryGetValue("2000", out var other) && other.ContainsKey("500"));
    }

    /// <summary>
    /// Two pilots in the game at the same moment are on two accounts: a guess
    /// that puts a pilot on the account of one they played alongside is dropped,
    /// and the next best stands if it is good enough on its own.
    /// </summary>
    [Fact]
    public void APilotIsNotPutOnTheAccountOfOneItPlayedAlongside()
    {
        var memory = new ClientSettingsMemory();
        memory.AccountOf["2000"] = "500";                                  // the player said so
        memory.Sightings["1000"] = new() { ["500"] = 3, ["600"] = 2 };
        Assert.Equal(AccountSource.Unknown, AccountEvidence.Resolve(memory, 1000).Source);   // too close to call

        Assert.True(AccountEvidence.SeenTogether(memory, new[] { 2000L, 1000L }));
        Assert.False(AccountEvidence.SeenTogether(memory, new[] { 1000L, 2000L }));        // the same pair again is nothing new
        Assert.True(AccountEvidence.WereTogether(memory, 1000, 2000));

        Assert.Equal(600, AccountEvidence.Resolve(memory, 1000).Account);
    }
}

/// <summary>A pilot's settings as one file, handed over and taken in.</summary>
public sealed class SettingsPackTests
{
    [Fact]
    public void WhatIsSavedToAFileComesBackAsAProfileWithItsNames()
    {
        using var desk = new Desk();
        desk.Put("core_char_90000024.dat", Stream.Character("overview", "market"));
        desk.Put("core_user_80000024.dat", Stream.Character("keys"));
        var profile = desk.Found();

        Directory.CreateDirectory(desk.Backups);
        var zip = Path.Combine(desk.Backups, "Fake Pilot 24" + SettingsPack.Extension);
        var packs = Path.Combine(desk.Backups, "packs");

        SettingsPack.Export(zip, profile.Characters.Concat(profile.Accounts),
            new Dictionary<long, string> { [90000024] = "Fake Pilot 24" });

        var result = SettingsPack.Import(zip, packs);

        Assert.True(result.Ok, result.Problem);
        Assert.Equal("Fake Pilot 24", result.Names[90000024]);

        var taken = SettingsPack.Taken(packs).Single();
        Assert.Equal("Fake Pilot 24", taken.Installation);
        Assert.Equal(90000024, taken.Characters.Single().Id);
        Assert.Equal(80000024, taken.Accounts.Single().Id);
        Assert.Equal(File.ReadAllBytes(profile.Characters[0].Path), File.ReadAllBytes(taken.Characters[0].Path));

        SettingsPack.Remove(taken, packs);
        Assert.Empty(SettingsPack.Taken(packs));
    }

    [Theory]
    [InlineData("sub/core_char_1.dat", true)]      // wants to be somewhere else
    [InlineData("readme.txt", true)]               // not a settings file
    [InlineData("core_char_1.dat", false)]         // named right, damaged inside
    public void AFileThatIsNotAPackIsRefusedWhole(string entryName, bool whole)
    {
        using var desk = new Desk();
        Directory.CreateDirectory(desk.Backups);
        var zip = Path.Combine(desk.Backups, "stranger.zip");
        var packs = Path.Combine(desk.Backups, "packs");

        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var good = archive.CreateEntry("core_char_7.dat").Open()) good.Write(Stream.Character("a"));
            var bytes = whole ? Stream.Character("b") : Stream.Character("b")[..^2];
            using var bad = archive.CreateEntry(entryName).Open();
            bad.Write(bytes);
        }

        var result = SettingsPack.Import(zip, packs);

        Assert.False(result.Ok);
        Assert.False(Directory.Exists(packs));
    }
}

public sealed class WholeProfileTests
{
    [Fact]
    public void AWholeProfileIsLaidOverAnotherAndFilesItLackedAreCreated()
    {
        using var desk = new Desk();
        desk.Put("core_char_1.dat", Stream.Character("one"));
        desk.Put("core_char_2.dat", Stream.Character("two"));
        desk.Put("core_user_10.dat", Stream.Character("keys"));

        var other = Path.Combine(desk.Root, "c_ccp_eve_tq_tranquility", "settings_Fleet");
        Directory.CreateDirectory(other);
        File.WriteAllBytes(Path.Combine(other, "core_char_1.dat"), Stream.Character("old", "layout"));

        var profiles = SettingsCatalog.Find(desk.Root);
        var source = profiles.Single(p => p.Name == "Default");
        var target = profiles.Single(p => p.Name == "Fleet");

        var steps = SettingsTransfer.PlanProfile(source, target);
        var result = SettingsTransfer.Apply(steps, desk.Root, desk.Backups, () => 0, new DateTime(2026, 9, 30, 22, 0, 0));

        Assert.True(result.Ok, result.Detail);
        Assert.Equal(3, result.Done);
        Assert.Equal(Stream.Character("one"), File.ReadAllBytes(Path.Combine(other, "core_char_1.dat")));
        Assert.True(File.Exists(Path.Combine(other, "core_char_2.dat")));
        Assert.True(File.Exists(Path.Combine(other, "core_user_10.dat")));

        // Only what was there to lose is in the copy.
        using var zip = ZipFile.OpenRead(result.Backup!);
        Assert.Equal("c_ccp_eve_tq_tranquility/settings_Fleet/core_char_1.dat", zip.Entries.Single().FullName);

        Assert.Empty(SettingsTransfer.PlanProfile(source, source));
    }
}

/// <summary>
/// The account pairing against a real game folder. Runs only when
/// OCTOPREVIEW_REAL_SETTINGS names one; says what it found, writes nothing.
/// </summary>
public sealed class RealMachineTests
{
    private readonly ITestOutputHelper _output;

    public RealMachineTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void PilotsArePlacedOnAccountsWithoutOnePointingAtTwo()
    {
        var root = Environment.GetEnvironmentVariable("OCTOPREVIEW_REAL_SETTINGS");
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;

        var profiles = SettingsCatalog.Find(root);
        var memory = new ClientSettingsMemory();
        AccountEvidence.Observe(memory, profiles);

        var pilots = profiles.SelectMany(p => p.Characters).Select(c => c.Id).Distinct().ToList();
        var placed = pilots.Where(id => AccountEvidence.Resolve(memory, id).Source == AccountSource.Learnt).ToList();
        var torn = memory.Sightings.Count(v => v.Value.Count > 1);

        _output.WriteLine($"profiles {profiles.Count}, pilots {pilots.Count}, placed {placed.Count}, seen with two accounts {torn}");
        foreach (var id in placed)
        {
            var answer = AccountEvidence.Resolve(memory, id);
            _output.WriteLine($"  {id} -> {answer.Account} x{answer.Times}");
        }

        Assert.NotEmpty(placed);
    }
}

/// <summary>
/// Going back is to a point of the player's choosing, not only the last one:
/// the copy made before the first of three transfers is the one that still
/// holds the layout somebody spent an evening on.
/// </summary>
public sealed class RestorePointTests
{
    private static readonly DateTime Now = new(2026, 9, 30, 22, 0, 0);

    [Fact]
    public void ACopySaysWhenItWasMadeBeforeWhatAndWhoseFilesItHolds()
    {
        using var desk = new Desk();
        desk.Put("core_char_1.dat", Stream.Character("reference"));
        desk.Put("core_char_2.dat", Stream.Character("two"));
        desk.Put("core_user_10.dat", Stream.Character("keys"));
        desk.Put("core_user_20.dat", Stream.Character("other"));
        var p = desk.Found();

        var steps = SettingsTransfer.Plan(
            p.Characters.Single(c => c.Id == 1), p.Characters.Where(c => c.Id == 2),
            p.Accounts.Single(a => a.Id == 10), p.Accounts.Where(a => a.Id == 20));
        var result = SettingsTransfer.Apply(steps, desk.Root, desk.Backups, () => 0, Now, "перед переносом с эталона Fake Pilot 24");

        var info = SettingsTransfer.Describe(result.Backup!)!;

        Assert.Equal(Now, info.When);
        Assert.Equal("перед переносом с эталона Fake Pilot 24", info.Note);
        Assert.Equal(2, info.Entries.Count);
        Assert.Contains(new BackupEntry("c_ccp_eve_tq_tranquility", "Default", 2, true), info.Entries);
        Assert.Contains(new BackupEntry("c_ccp_eve_tq_tranquility", "Default", 20, false), info.Entries);

        Assert.Null(SettingsTransfer.Describe(Path.Combine(desk.Backups, "not-there.zip")));
    }

    [Fact]
    public void AnyEarlierPointCanBeGoneBackToAndTheNoteInsideIsNotRestoredAsAFile()
    {
        using var desk = new Desk();
        desk.Put("core_char_1.dat", Stream.Character("first", "reference"));
        desk.Put("core_char_2.dat", Stream.Character("the", "evening", "layout"));
        desk.Put("core_char_3.dat", Stream.Character("second", "reference", "entirely"));
        var p = desk.Found();
        var target = p.Characters.Single(c => c.Id == 2);
        var original = File.ReadAllBytes(target.Path);

        SettingsFile[] none = Array.Empty<SettingsFile>();
        var first = SettingsTransfer.Apply(
            SettingsTransfer.Plan(p.Characters.Single(c => c.Id == 1), new[] { target }, null, none),
            desk.Root, desk.Backups, () => 0, Now, "first");
        var second = SettingsTransfer.Apply(
            SettingsTransfer.Plan(p.Characters.Single(c => c.Id == 3), new[] { target }, null, none),
            desk.Root, desk.Backups, () => 0, Now.AddMinutes(5), "second");

        // Newest first, each with its own note.
        var points = SettingsTransfer.Backups(desk.Backups).Select(SettingsTransfer.Describe).ToList();
        Assert.Equal(new[] { "second", "first" }, points.Select(x => x!.Note));

        // Not the last copy - the one before it.
        var back = SettingsTransfer.Restore(first.Backup!, desk.Root, desk.Backups, () => 0, Now.AddMinutes(9), "going back");

        Assert.True(back.Ok, back.Detail);
        Assert.Equal(1, back.Done);
        Assert.Equal(original, File.ReadAllBytes(target.Path));
        Assert.DoesNotContain(Directory.GetFiles(desk.Root, "*", SearchOption.AllDirectories), f => f.EndsWith(".txt"));
        Assert.Equal("going back", SettingsTransfer.Describe(back.Backup!)!.Note);
    }
}

/// <summary>
/// The standing order: when the clients are closed, the reference's window
/// layout goes to the chosen pilots - the ones that drifted, and only them.
/// </summary>
public sealed class LayoutSyncTests
{
    private static readonly DateTime Now = new(2026, 9, 30, 23, 30, 0);

    private static (Desk Desk, LayoutSyncRule Rule) Fleet()
    {
        var desk = new Desk();
        desk.Put("core_char_1.dat", Stream.Character("reference", "layout"));
        desk.Put("core_char_2.dat", Stream.Character("drifted"));
        desk.Put("core_char_3.dat", Stream.Character("reference", "layout"));   // not flown: still last time's copy
        desk.Put("core_char_4.dat", Stream.Character("not", "in", "the", "rule"));
        desk.Put("core_user_10.dat", Stream.Character("overview"));

        var rule = new LayoutSyncRule
        {
            Enabled = true,
            SourceProfile = "c_ccp_eve_tq_tranquility/Default",
            Reference = "1",
            Receivers = { "2", "3" },
        };
        return (desk, rule);
    }

    private static byte[] Read(Desk desk, string name) => File.ReadAllBytes(Path.Combine(desk.Profile, name));

    [Fact]
    public void OnlyThePilotsThatDriftedAreWrittenAndNothingElseIsTouched()
    {
        var (desk, rule) = Fleet();
        using (desk)
        {
            var outsider = Read(desk, "core_char_4.dat");
            var account = Read(desk, "core_user_10.dat");

            var result = LayoutSync.Run(rule, SettingsCatalog.Find(desk.Root), desk.Root, desk.Backups, () => 0, Now, "on its own");

            Assert.Equal(SyncOutcome.Done, result.Outcome);
            Assert.Equal(1, result.Pilots);
            Assert.Equal(Read(desk, "core_char_1.dat"), Read(desk, "core_char_2.dat"));
            Assert.Equal(outsider, Read(desk, "core_char_4.dat"));
            Assert.Equal(account, Read(desk, "core_user_10.dat"));

            // The copy is the tool's own kind, says why it was made, and holds the one file it overwrote.
            var info = SettingsTransfer.Describe(result.Backup!)!;
            Assert.True(info.Automatic);
            Assert.Equal("on its own", info.Note);
            Assert.Equal(new BackupEntry("c_ccp_eve_tq_tranquility", "Default", 2, true), info.Entries.Single());
        }
    }

    [Fact]
    public void AnEveningWithNoChangesWritesNothingAndKeepsNoCopy()
    {
        var (desk, rule) = Fleet();
        using (desk)
        {
            LayoutSync.Run(rule, SettingsCatalog.Find(desk.Root), desk.Root, desk.Backups, () => 0, Now);

            var again = LayoutSync.Run(rule, SettingsCatalog.Find(desk.Root), desk.Root, desk.Backups, () => 0, Now.AddHours(3));

            Assert.Equal(SyncOutcome.NothingToDo, again.Outcome);
            Assert.Single(SettingsTransfer.Backups(desk.Backups));
        }
    }

    [Fact]
    public void NothingHappensWhileAClientIsUpOrTheRuleIsOffOrEmpty()
    {
        var (desk, rule) = Fleet();
        using (desk)
        {
            var before = Read(desk, "core_char_2.dat");
            var profiles = SettingsCatalog.Find(desk.Root);

            Assert.Equal(SyncOutcome.ClientsRunning, LayoutSync.Run(rule, profiles, desk.Root, desk.Backups, () => 2, Now).Outcome);

            rule.Enabled = false;
            Assert.Equal(SyncOutcome.Off, LayoutSync.Run(rule, profiles, desk.Root, desk.Backups, () => 0, Now).Outcome);

            rule.Enabled = true;
            rule.Receivers.Clear();
            Assert.Equal(SyncOutcome.NoRule, LayoutSync.Run(rule, profiles, desk.Root, desk.Backups, () => 0, Now).Outcome);

            rule.Receivers.Add("2");
            rule.Reference = "999";
            Assert.Equal(SyncOutcome.ReferenceMissing, LayoutSync.Run(rule, profiles, desk.Root, desk.Backups, () => 0, Now).Outcome);

            Assert.Equal(before, Read(desk, "core_char_2.dat"));
            Assert.False(Directory.Exists(desk.Backups));
        }
    }

    [Fact]
    public void TheToolsOwnCopiesNeverPushOutTheOnesMadeByHand()
    {
        var (desk, rule) = Fleet();
        using (desk)
        {
            var p = desk.Found();
            var byHand = SettingsTransfer.Apply(
                SettingsTransfer.Plan(p.Characters.Single(c => c.Id == 4), new[] { p.Characters.Single(c => c.Id == 3) }, null, Array.Empty<SettingsFile>()),
                desk.Root, desk.Backups, () => 0, Now.AddDays(-60), "by hand, long ago");

            // A month of evenings, the receiver drifting every time.
            for (var evening = 0; evening < SettingsTransfer.AutoBackupsKept + 12; evening++)
            {
                desk.Put("core_char_2.dat", Stream.Character("drifted", evening.ToString()));
                var run = LayoutSync.Run(rule, SettingsCatalog.Find(desk.Root), desk.Root, desk.Backups, () => 0, Now.AddDays(evening));
                Assert.Equal(SyncOutcome.Done, run.Outcome);
            }

            var copies = SettingsTransfer.Backups(desk.Backups).Select(SettingsTransfer.Describe).ToList();
            Assert.Equal(SettingsTransfer.AutoBackupsKept, copies.Count(c => c!.Automatic));
            Assert.Contains(copies, c => c!.Path == byHand.Backup);

            // One timeline, newest first, whoever made the copy.
            Assert.Equal(copies.Select(c => c!.When).OrderByDescending(w => w), copies.Select(c => c!.When));
            Assert.Equal(byHand.Backup, copies[^1]!.Path);
        }
    }
}
