//! Generated test entries. Nothing here touches the user's vault: the data is made up
//! from fixed word lists with a seeded generator, so every run shows the same entries.

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Kind {
    Login = 0,
    SshKey = 1,
    Card = 2,
    Host = 3,
}

impl Kind {
    pub const ALL: [Kind; 4] = [Kind::Login, Kind::SshKey, Kind::Card, Kind::Host];

    pub fn from_index(index: i32) -> Option<Kind> {
        Self::ALL.get(usize::try_from(index).ok()?).copied()
    }
}

pub struct Group {
    pub name: &'static str,
    pub glyph: &'static str,
}

pub const GROUPS: [Group; 4] = [
    Group { name: "Work", glyph: "\u{E821}" },
    Group { name: "VPN", glyph: "\u{E774}" },
    Group { name: "Personal", glyph: "\u{E77B}" },
    Group { name: "Finance", glyph: "\u{E825}" },
];

pub struct FieldData {
    pub label: &'static str,
    pub value: String,
    pub secret: bool,
    pub copy: bool,
    pub mono: bool,
}

impl FieldData {
    fn plain(label: &'static str, value: String) -> Self {
        Self { label, value, secret: false, copy: true, mono: false }
    }

    fn secret(label: &'static str, value: String) -> Self {
        Self { label, value, secret: true, copy: true, mono: true }
    }
}

pub struct Entry {
    pub id: i32,
    pub kind: Kind,
    pub name: String,
    pub subtitle: String,
    pub group: Option<usize>,
    /// Seconds since the Unix epoch.
    pub created: i64,
    pub modified: i64,
    pub brand: i32,
    pub fields: Vec<FieldData>,
    pub notes: String,
    /// Login: (prefix, host, suffix) of the site address.
    pub website: Option<[String; 3]>,
    /// Host: (name, type) of the linked SSH key.
    pub linked_key: Option<[String; 2]>,
}

/// "Today" of the test data, so the generated dates do not depend on the clock.
pub const NOW: i64 = 1_796_558_400; // 2026-12-06 12:00:00 UTC

/// Field labels of a new entry of `kind`.
pub fn empty_fields(kind: Kind) -> Vec<FieldData> {
    let labels: &[(&str, bool)] = match kind {
        Kind::Login => &[("Login", false), ("Password", true)],
        Kind::SshKey => &[("Public key", false), ("Private key", true), ("Passphrase", true)],
        Kind::Card => &[
            ("Card number", true),
            ("Cardholder", false),
            ("Valid thru", false),
            ("CVV/CVC", true),
            ("PIN", true),
        ],
        Kind::Host => &[("Hostname", false), ("Port", false), ("Username", false)],
    };
    labels
        .iter()
        .map(|&(label, secret)| if secret { FieldData::secret(label, String::new()) } else { FieldData::plain(label, String::new()) })
        .collect()
}

/// Text under the name in the list, derived from the fields like the WPF view models do.
pub fn subtitle_of(kind: Kind, fields: &[FieldData]) -> String {
    let value = |i: usize| fields.get(i).map_or("", |f| f.value.as_str());
    match kind {
        Kind::Login => value(0).to_owned(),
        Kind::SshKey => value(0).split_whitespace().next().unwrap_or("").to_owned(),
        Kind::Card => {
            let digits: String = value(0).chars().filter(char::is_ascii_digit).collect();
            if digits.len() >= 4 { format!("•••• {}", &digits[digits.len() - 4..]) } else { String::new() }
        }
        Kind::Host => match (value(2), value(0)) {
            ("", host) => host.to_owned(),
            (user, host) => format!("{user}@{host}"),
        },
    }
}

/// xorshift64*: enough randomness for test data, no dependency.
struct Rng(u64);

impl Rng {
    fn next(&mut self) -> u64 {
        self.0 ^= self.0 >> 12;
        self.0 ^= self.0 << 25;
        self.0 ^= self.0 >> 27;
        self.0.wrapping_mul(0x2545_F491_4F6C_DD1D)
    }

    fn below(&mut self, n: usize) -> usize {
        (self.next() % n as u64) as usize
    }

    fn pick<'a, T>(&mut self, items: &'a [T]) -> &'a T {
        &items[self.below(items.len())]
    }

    fn chance(&mut self, percent: usize) -> bool {
        self.below(100) < percent
    }

    fn chars(&mut self, alphabet: &[u8], len: usize) -> String {
        (0..len).map(|_| char::from(*self.pick(alphabet))).collect()
    }

    fn digits(&mut self, len: usize) -> String {
        self.chars(b"0123456789", len)
    }
}

const SITES: [(&str, &str, &str); 30] = [
    ("GitHub", "github.com", "/login"),
    ("Google", "accounts.google.com", ""),
    ("Yandex", "passport.yandex.ru", "/auth"),
    ("Amazon", "www.amazon.com", "/ap/signin"),
    ("Netflix", "www.netflix.com", "/login"),
    ("Steam", "store.steampowered.com", "/login"),
    ("Microsoft", "login.live.com", ""),
    ("Apple ID", "appleid.apple.com", ""),
    ("Dropbox", "www.dropbox.com", "/login"),
    ("Slack", "app.slack.com", ""),
    ("Notion", "www.notion.so", "/login"),
    ("Figma", "www.figma.com", "/login"),
    ("GitLab", "gitlab.com", "/users/sign_in"),
    ("Atlassian", "id.atlassian.com", "/login"),
    ("Spotify", "accounts.spotify.com", ""),
    ("Telegram", "web.telegram.org", ""),
    ("VK", "vk.com", ""),
    ("Ozon", "www.ozon.ru", ""),
    ("Wildberries", "www.wildberries.ru", ""),
    ("Habr", "habr.com", "/ru/auth"),
    ("Stack Overflow", "stackoverflow.com", "/users/login"),
    ("Reddit", "www.reddit.com", "/login"),
    ("LinkedIn", "www.linkedin.com", "/login"),
    ("Zoom", "zoom.us", "/signin"),
    ("DigitalOcean", "cloud.digitalocean.com", "/login"),
    ("Hetzner", "accounts.hetzner.com", "/login"),
    ("Cloudflare", "dash.cloudflare.com", "/login"),
    ("Docker Hub", "hub.docker.com", "/login"),
    ("npm", "www.npmjs.com", "/login"),
    ("crates.io", "crates.io", ""),
];
const ACCOUNT_TAGS: [&str; 5] = ["work", "personal", "test", "old", "family"];
const USERS: [&str; 8] = ["alex", "maria", "dev", "admin", "a.petrov", "support", "ops", "team"];
const MAIL_DOMAINS: [&str; 3] = ["example.com", "mail.test", "corp.example"];
const KEY_NAMES: [&str; 8] = ["work-laptop", "home-pc", "build-agent", "ci-runner", "deploy", "backup-nas", "raspberry-pi", "gitlab-runner"];
const KEY_TYPES: [&str; 3] = ["ssh-ed25519", "ssh-ed25519", "ssh-rsa"];
const CARD_NAMES: [&str; 8] = ["Everyday card", "Savings", "Travel", "Online shopping", "Family", "Salary", "Virtual card", "Business"];
const HOLDERS: [&str; 4] = ["ALEX PETROV", "MARIA IVANOVA", "IVAN SMIRNOV", "OLGA KUZNETSOVA"];
const HOST_NAMES: [&str; 10] = ["Web server", "Home server", "VPN gateway", "Database", "Build server", "Mail server", "Router", "NAS", "Staging", "Monitoring"];
const HOST_USERS: [&str; 4] = ["root", "deploy", "admin", "ubuntu"];
const NOTES: [&str; 5] = [
    "Recovery codes are kept offline.",
    "Shared with the team, rotate every quarter.",
    "Created for the migration, remove after March.",
    "2FA is on the phone.",
    "",
];
const BASE64: &[u8] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
const PASSWORD_CHARS: &[u8] = b"ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%&*-_";

/// `count` entries spread over the last three years, newest dates first in no particular order.
pub fn generate(count: usize, first_id: i32, seed: u64) -> Vec<Entry> {
    let mut rng = Rng(seed);
    let mut entries = Vec::with_capacity(count);
    for i in 0..count {
        let kind = match rng.below(100) {
            0..60 => Kind::Login,
            60..70 => Kind::SshKey,
            70..82 => Kind::Card,
            _ => Kind::Host,
        };
        let created = NOW - rng.below(3 * 365 * 24 * 3600) as i64;
        let modified = created + rng.below((NOW - created) as usize + 1) as i64;
        let mut entry = Entry {
            id: first_id + i as i32,
            kind,
            name: String::new(),
            subtitle: String::new(),
            group: if rng.chance(45) { Some(rng.below(GROUPS.len())) } else { None },
            created,
            modified,
            brand: 0,
            fields: Vec::new(),
            notes: if rng.chance(20) { (*rng.pick(&NOTES)).to_owned() } else { String::new() },
            website: None,
            linked_key: None,
        };
        fill(&mut rng, &mut entry);
        entry.subtitle = subtitle_of(kind, &entry.fields);
        entries.push(entry);
    }
    entries
}

fn fill(rng: &mut Rng, entry: &mut Entry) {
    match entry.kind {
        Kind::Login => {
            let (site, host, path) = *rng.pick(&SITES);
            entry.name = if rng.chance(35) { format!("{site} ({})", rng.pick(&ACCOUNT_TAGS)) } else { site.to_owned() };
            let login = format!("{}@{}", rng.pick(&USERS), rng.pick(&MAIL_DOMAINS));
            let length = 12 + rng.below(9);
            let password = rng.chars(PASSWORD_CHARS, length);
            entry.fields = vec![FieldData::plain("Login", login), FieldData::secret("Password", password)];
            entry.website = Some(["https://".to_owned(), host.to_owned(), path.to_owned()]);
        }
        Kind::SshKey => {
            let key_type = *rng.pick(&KEY_TYPES);
            entry.name = format!("{}-{}", rng.pick(&KEY_NAMES), rng.below(90) + 10);
            let public = format!("{key_type} AAAAC3NzaC1lZDI1NTE5AAAAI{} {}", rng.chars(BASE64, 43), entry.name);
            entry.fields = vec![
                FieldData::plain("Public key", public),
                FieldData { copy: false, ..FieldData::plain("Fingerprint", format!("SHA256:{}", rng.chars(BASE64, 43))) },
                FieldData::secret("Private key", format!("-----BEGIN OPENSSH PRIVATE KEY----- {}", rng.chars(BASE64, 64))),
                FieldData::secret("Passphrase", rng.chars(PASSWORD_CHARS, 14)),
            ];
        }
        Kind::Card => {
            entry.brand = rng.below(9) as i32;
            entry.name = (*rng.pick(&CARD_NAMES)).to_owned();
            let prefix = ["2200", "4276", "5536", "6762", "2202", "3714", "6212", "3530", "6011"][entry.brand as usize];
            let rest = rng.digits(12);
            let number = format!("{prefix} {} {} {}", &rest[0..4], &rest[4..8], &rest[8..12]);
            entry.fields = vec![
                FieldData::secret("Card number", number),
                FieldData::plain("Cardholder", (*rng.pick(&HOLDERS)).to_owned()),
                FieldData::plain("Valid thru", format!("{:02}/{}", rng.below(12) + 1, 27 + rng.below(5))),
                FieldData::secret("CVV/CVC", rng.digits(3)),
                FieldData::secret("PIN", rng.digits(4)),
            ];
        }
        Kind::Host => {
            entry.name = format!("{} {}", rng.pick(&HOST_NAMES), rng.below(50) + 1);
            let net = *rng.pick(&["192.0.2", "198.51.100", "203.0.113"]);
            let host = format!("{net}.{}", rng.below(254) + 1);
            let port = if rng.chance(80) { "22" } else { "2222" };
            let user = *rng.pick(&HOST_USERS);
            entry.fields = vec![
                FieldData::plain("Hostname", host),
                FieldData { copy: false, ..FieldData::plain("Port", port.to_owned()) },
                FieldData::plain("Username", user.to_owned()),
            ];
            entry.linked_key = Some([format!("{}-{}", rng.pick(&KEY_NAMES), rng.below(90) + 10), (*rng.pick(&KEY_TYPES)).to_owned()]);
        }
    }
}

const MONTHS: [&str; 12] = [
    "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December",
];

/// (year, month 1..=12, day) of a day count since 1970-01-01 (H. Hinnant's `civil_from_days`).
fn civil(days: i64) -> (i64, u32, u32) {
    let z = days + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z.rem_euclid(146_097);
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let month = if mp < 10 { mp + 3 } else { mp - 9 } as u32;
    (yoe + era * 400 + i64::from(month <= 2), month, day)
}

/// "December 2026": the list group of a date.
pub fn month_header(time: i64) -> String {
    let (year, month, _) = civil(time.div_euclid(86_400));
    format!("{} {year}", MONTHS[month as usize - 1])
}

/// Month key for grouping, ordered like the dates.
pub fn month_key(time: i64) -> i64 {
    let (year, month, _) = civil(time.div_euclid(86_400));
    year * 12 + i64::from(month)
}

/// "27-11-2026, 01:31:28" (`ModifiedFormatted` in the WPF resources).
pub fn format_time(time: i64) -> String {
    let (year, month, day) = civil(time.div_euclid(86_400));
    let secs = time.rem_euclid(86_400);
    format!("{day:02}-{month:02}-{year}, {:02}:{:02}:{:02}", secs / 3600, secs / 60 % 60, secs % 60)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn dates() {
        assert_eq!(format_time(NOW), "06-12-2026, 12:00:00");
        assert_eq!(month_header(NOW), "December 2026");
        assert_eq!(format_time(0), "01-01-1970, 00:00:00");
    }

    #[test]
    fn thousand_entries() {
        let entries = generate(1000, 1, 7);
        assert_eq!(entries.len(), 1000);
        assert!(entries.iter().all(|e| !e.name.is_empty() && e.created <= e.modified && e.modified <= NOW));
        for kind in Kind::ALL {
            assert!(entries.iter().any(|e| e.kind == kind));
        }
    }
}
