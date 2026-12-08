using Erapkey.Core.Models;
using Erapkey.WinUI.Helpers;

namespace Erapkey.WinUI.ViewModels;

/// <summary>Synthetic entries for the mock-up. Nothing is read from or written to disk.</summary>
internal static class DemoData
{
    public static void Fill(MainViewModel main)
    {
        var work = new PasswordGroup(Guid.NewGuid(), L.Get("GroupIconWork"), "\uE821");
        var home = new PasswordGroup(Guid.NewGuid(), L.Get("GroupIconHome"), "\uE80F");
        var finance = new PasswordGroup(Guid.NewGuid(), L.Get("GroupIconFinance"), "\uE8C7");
        main.Groups.AddRange(new[] { work, home, finance });

        var now = DateTime.UtcNow;
        var deployKey = Entry("Deploy key", new SshKeyEntry
        {
            KeyType = "ED25519",
            Fingerprint = "SHA256:Xm3ZJpU0+demo0nly9k2vQ1kHq7sL4tNw8rC5yEaB6o",
            PublicKey = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIDemoOnlyNotARealKeyJustForTheMockup0000 deploy@example.test",
            PrivateKey = "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQ== demo only, not a key\n-----END OPENSSH PRIVATE KEY-----",
            Passphrase = "synthetic passphrase",
            IsEncrypted = true
        }, work.Id, now.AddDays(-120), now.AddDays(-30));
        var homeKey = Entry("Home lab", new SshKeyEntry
        {
            KeyType = "RSA 4096",
            Fingerprint = "SHA256:9fQe2demoK7mVb1xYt0LpW3nR8sZ4cH6uJ2aD5gE1kM",
            PublicKey = "ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAACAQDemoOnlyNotARealKey home@example.test",
            PrivateKey = "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAACmFlczI1Ni1jdHI= demo only, not a key\n-----END OPENSSH PRIVATE KEY-----"
        }, home.Id, now.AddDays(-200), now.AddDays(-200));
        var keys = new[] { deployKey, homeKey }
            .Select(k => new SshKeyOption(k.Id, k.Name, ((SshKeyEntry)k.Data).KeyType)).ToList();

        EntryViewModel[] entries =
        [
            Entry("GitHub", new LoginEntry
            {
                Login = "andrei@example.test",
                Password = "Synthetic-only!42",
                Website = "https://github.com/login",
                Totp = new TotpConfiguration { SecretBase32 = "JBSWY3DPEHPK3PXP" },
                History =
                [
                    new PasswordHistoryItem(now.AddDays(-60), "Old-synthetic-1"),
                    new PasswordHistoryItem(now.AddDays(-200), "Older-synthetic-0")
                ]
            }, work.Id, now.AddDays(-300), now.AddDays(-3), "Demo account for comparing the desktop layouts."),
            Entry("Mail", new LoginEntry { Login = "andrei@example.test", Password = "correct horse battery staple", Website = "https://mail.example.test" },
                null, now.AddDays(-400), now.AddDays(-40)),
            Entry("Steam", new LoginEntry { Login = "player@example.test", Password = "qwerty", Website = "https://store.steampowered.com" },
                home.Id, now.AddDays(-90), now.AddDays(-90)),
            Entry("Router", new LoginEntry { Login = "admin", Password = "Synthetic-Router-Pass", Website = "http://192.168.0.1" },
                home.Id, now.AddDays(-20), now.AddDays(-2)),
            Entry("Work portal", new LoginEntry { Login = "demo@example.test", Password = "W0rk-Synthetic#", Website = "https://work.example.test/sso" },
                work.Id, now.AddDays(-150), now.AddDays(-10)),
            Entry("Bank", new LoginEntry { Login = "demo-client", Password = "Synthetic-Bank-2026", Website = "https://bank.example.test" },
                finance.Id, now.AddDays(-35), now.AddDays(-35)),
            Entry("Visa Platinum", new CardEntry { Number = "4111 1111 1111 1111", Holder = "DEMO USER", Expiry = "08/29", Cvv = "123", Pin = "0000", Brand = CardBrand.Visa },
                finance.Id, now.AddDays(-250), now.AddDays(-60)),
            Entry("Mir travel", new CardEntry { Number = "2200 0000 0000 0004", Holder = "DEMO USER", Expiry = "01/25", Cvv = "456", Brand = CardBrand.Mir },
                finance.Id, now.AddDays(-500), now.AddDays(-500)),
            deployKey,
            homeKey,
            Entry("Build server", new HostEntry { Hostname = "build.example.test", Username = "deploy", SshKey = keys[0], SshKeyOptions = keys },
                work.Id, now.AddDays(-110), now.AddDays(-15)),
            Entry("NAS", new HostEntry { Hostname = "nas.home.test", Port = 2222, Username = "admin", SshKey = keys[1], SshKeyOptions = keys },
                home.Id, now.AddDays(-180), now.AddDays(-180))
        ];
        foreach (var entry in entries)
            main.Passwords.Entries.Add(entry);

        main.Trash.Add(Entry("Old forum", new LoginEntry { Login = "nickname", Password = "123456", Website = "https://forum.example.test" },
            null, now.AddDays(-900), now.AddDays(-700)), now.AddDays(-12));
        main.Trash.Add(Entry("Expired card", new CardEntry { Number = "5500 0000 0000 0004", Holder = "DEMO USER", Expiry = "03/24", Brand = CardBrand.Mastercard },
            null, now.AddDays(-800), now.AddDays(-800)), now.AddDays(-2));
    }

    private static EntryViewModel Entry(string name, EntryData data, Guid? group, DateTime created, DateTime modified, string other = "") =>
        new(data) { Name = name, GroupId = group, CreationTime = created, LastModifiedTime = modified, Other = other };
}
