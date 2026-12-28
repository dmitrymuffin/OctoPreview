using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OctoPreview.ClientSettings;
using OctoPreview.Config;
using OctoPreview.Controls;
using OctoPreview.Logs;
using Xunit;
using Xunit.Abstractions;

namespace OctoPreview.Tests.ClientSettings;

/// <summary>
/// The transfer page against a real game folder - on a copy of it, never the
/// folder itself. Runs only when OCTOPREVIEW_REAL_SETTINGS names one: the
/// settings files are copied into a sandbox, one pilot is made the reference
/// and everyone else ticked, as the page does, and the copy is carried out -
/// the windows alone, then the account's half alone. Every file is then held
/// against the reference byte for byte, the dated copy is put back, and every
/// file must be what it was before.
/// </summary>
public sealed class RealTransferTests
{
    private readonly ITestOutputHelper _output;

    public RealTransferTests(ITestOutputHelper output) => _output = output;

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(p => p, Hash);

    [Fact]
    public void FromOnePilotToAllOnACopyOfTheRealFolderAndBack()
    {
        var real = Environment.GetEnvironmentVariable("OCTOPREVIEW_REAL_SETTINGS");
        if (string.IsNullOrEmpty(real) || !Directory.Exists(real)) return;

        var sandbox = Path.Combine(Path.GetTempPath(), "octo-real-transfer-" + Guid.NewGuid().ToString("N")[..8]);
        var root = Path.Combine(sandbox, "EVE");
        var copies = Path.Combine(sandbox, "copies");
        try
        {
            // Only the settings: the .dat, .yaml and .ini files, with their times kept.
            foreach (var file in Directory.EnumerateFiles(real, "*", SearchOption.AllDirectories)
                         .Where(f => f.Contains(Path.DirectorySeparatorChar + "settings_") && (f.EndsWith(".dat") || f.EndsWith(".yaml") || f.EndsWith(".ini"))))
            {
                var to = Path.Combine(root, Path.GetRelativePath(real, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
                File.SetLastWriteTime(to, File.GetLastWriteTime(file));
            }

            var profile = SettingsCatalog.Find(root).OrderByDescending(p => p.Characters.Count).First();
            var before = Snapshot(root);
            _output.WriteLine($"sandbox profile {profile.Key}: {profile.Characters.Count} pilots, {profile.Accounts.Count} accounts, {before.Count} files");

            Sta.Run(() =>
            {
                var config = new AppConfig();
                config.ClientSettings.LastProfile = config.ClientSettings.LastTarget = profile.Key;
                var panel = new ClientSettingsPanel(config, () => { }, LogFolders.Resolve(Path.Combine(sandbox, "no-logs")), () => { },
                    root, Path.Combine(sandbox, "packs"), copies) { ClientsRunning = () => 0 };
                panel.Listed(SettingsCatalog.Find(root), new Dictionary<long, string>());

                // The reference: the freshest pilot whose account the files themselves give away.
                var reference = profile.Characters.OrderByDescending(c => c.Modified)
                    .First(c => AccountEvidence.Resolve(config.ClientSettings, c.Id).Account is not null);
                var referenceAccount = AccountEvidence.Resolve(config.ClientSettings, reference.Id).Account!.Value;
                _output.WriteLine($"reference {reference.Id} on account {referenceAccount}");

                // --- the windows alone, from one pilot to everyone ---------------------
                config.ClientSettings.WithWindows = true;
                config.ClientSettings.WithAccount = false;
                panel.MakeReference(reference.Id);
                panel.Carry();

                var now = SettingsCatalog.Find(root).Single(p => p.Key == profile.Key);
                var want = Hash(reference.Path);
                Assert.All(now.Characters, c => Assert.Equal(want, Hash(c.Path)));
                Assert.All(now.Accounts, a => Assert.Equal(before[a.Path], Hash(a.Path)));       // the account half untouched
                _output.WriteLine($"windows: {now.Characters.Count - 1} pilots now hold the reference's file");

                var point = Assert.Single(SettingsTransfer.Backups(copies));
                Assert.True(SettingsTransfer.Restore(point, root, copies, () => 0, note: "test").Ok);
                Assert.Equal(before, Snapshot(root));
                _output.WriteLine("windows: put back, every file as it was");

                // --- the account's half alone ---------------------------------------------
                config.ClientSettings.WithWindows = false;
                config.ClientSettings.WithAccount = true;
                panel.Listed(SettingsCatalog.Find(root), new Dictionary<long, string>());
                panel.MakeReference(reference.Id);
                panel.Carry();

                now = SettingsCatalog.Find(root).Single(p => p.Key == profile.Key);
                var account = now.Accounts.Single(a => a.Id == referenceAccount);
                var changed = now.Accounts.Where(a => Hash(a.Path) != before[a.Path]).ToList();
                Assert.NotEmpty(changed);
                Assert.All(changed, a => Assert.Equal(Hash(account.Path), Hash(a.Path)));
                Assert.All(now.Characters, c => Assert.Equal(before[c.Path], Hash(c.Path)));     // the windows untouched
                _output.WriteLine($"account half: {changed.Count} of {now.Accounts.Count - 1} other accounts now hold the reference's file");

                var newest = SettingsTransfer.Backups(copies).OrderByDescending(File.GetLastWriteTime).First();
                Assert.True(SettingsTransfer.Restore(newest, root, copies, () => 0, note: "test").Ok);
                Assert.Equal(before, Snapshot(root));
                _output.WriteLine("account half: put back, every file as it was");
            });
        }
        finally
        {
            try { Directory.Delete(sandbox, recursive: true); } catch (IOException) { }
        }
    }
}
