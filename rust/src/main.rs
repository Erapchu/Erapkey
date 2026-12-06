// No console window in release builds.
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

//! Experimental Rust + Slint port of the Erapkey main window. The data is generated
//! (see `data.rs`); there is no cryptography and no access to a real vault.

mod data;

use std::cell::RefCell;
use std::rc::Rc;
use std::time::{SystemTime, UNIX_EPOCH};

use data::{Entry, FieldData, GROUPS, Kind};
use slint::{ModelRc, SharedString, VecModel};

slint::include_modules!();

/// Heights of list rows; must match `ListMetrics` in ui/passwords.slint.
const HEADER_HEIGHT: f32 = 32.0;
const ROW_HEIGHT: f32 = 58.0;

const TEST_ENTRIES: usize = 1000;
const TEST_DELETED: usize = 15;

/// Navigation targets, as in the `Nav` global of ui/state.slint.
const NAV_ALL: i32 = 0;
const NAV_FIRST_GROUP: i32 = 10;
const NAV_TRASH: i32 = 100;
const NAV_SETTINGS: i32 = 200;

const CATEGORY_NAMES: [&str; 4] = ["Passwords", "SSH keys", "Bank cards", "Hosts"];

#[derive(Clone, Copy, PartialEq, Eq)]
enum SortBy {
    Name,
    Created,
    Modified,
}

/// The entry being edited or added.
struct Draft {
    id: Option<i32>,
    kind: Kind,
    name: String,
    fields: Vec<FieldData>,
    notes: String,
    group: Option<usize>,
}

struct State {
    entries: Vec<Entry>,
    trash: Vec<Entry>,
    next_id: i32,
    nav: i32,
    /// Lower-case search text.
    search: String,
    sort: SortBy,
    descending: bool,
    selected: Option<i32>,
    /// Offsets of the group headers in the list, for the sticky header. The first group
    /// has no row of its own: the sticky header shows it.
    headers: Vec<(f32, SharedString)>,
    rows: Rc<VecModel<Row>>,
    draft: Option<Draft>,
}

impl State {
    fn new() -> Self {
        let entries = data::generate(TEST_ENTRIES, 1, 0x5EED_E4A9_0000_0001);
        let trash = data::generate(TEST_DELETED, TEST_ENTRIES as i32 + 1, 0x7EA5_0000_0000_0002);
        Self {
            next_id: (TEST_ENTRIES + TEST_DELETED) as i32 + 1,
            entries,
            trash,
            nav: NAV_ALL,
            search: String::new(),
            sort: SortBy::Modified,
            descending: true,
            selected: None,
            headers: Vec::new(),
            rows: Rc::new(VecModel::default()),
            draft: None,
        }
    }

    fn source(&self) -> &[Entry] {
        if self.nav == NAV_TRASH { &self.trash } else { &self.entries }
    }

    fn find(&self, id: i32) -> Option<&Entry> {
        self.entries.iter().chain(&self.trash).find(|e| e.id == id)
    }

    fn is_shown(&self, entry: &Entry) -> bool {
        let in_nav = match self.nav {
            NAV_ALL | NAV_TRASH => true,
            nav @ 1..=4 => entry.kind as i32 == nav - 1,
            nav => entry.group == usize::try_from(nav - NAV_FIRST_GROUP).ok(),
        };
        in_nav
            && (self.search.is_empty()
                || entry.name.to_lowercase().contains(&self.search)
                || entry.subtitle.to_lowercase().contains(&self.search))
    }

    /// Key and title of the list group of an entry: its initial when sorting by name,
    /// else the month of the sorted date.
    fn group_of(&self, entry: &Entry) -> (i64, String) {
        match self.sort {
            SortBy::Name => {
                let initial = entry.name.chars().next().map_or(' ', |c| c.to_uppercase().next().unwrap_or(c));
                (i64::from(u32::from(initial)), initial.to_string())
            }
            SortBy::Created => (data::month_key(entry.created), data::month_header(entry.created)),
            SortBy::Modified => (data::month_key(entry.modified), data::month_header(entry.modified)),
        }
    }

    /// Rebuilds the list rows after a change of navigation, search, sort or entries.
    /// `to_top` scrolls the list back to its start (a new view rather than an edit).
    fn refresh(&mut self, ui: &AppWindow, to_top: bool) {
        let mut shown: Vec<&Entry> = self.source().iter().filter(|e| self.is_shown(e)).collect();
        match self.sort {
            SortBy::Name => shown.sort_by_cached_key(|e| e.name.to_lowercase()),
            SortBy::Created => shown.sort_by_key(|e| e.created),
            SortBy::Modified => shown.sort_by_key(|e| e.modified),
        }
        if self.descending {
            shown.reverse();
        }

        let mut rows = Vec::with_capacity(shown.len() + 40);
        let mut headers = Vec::new();
        let mut y = 0.0;
        let mut group = None;
        for entry in &shown {
            let (key, title) = self.group_of(entry);
            if group != Some(key) {
                let title = SharedString::from(title);
                if group.is_some() {
                    rows.push(Row { header: title.clone(), ..Row::default() });
                    headers.push((y, title));
                    y += HEADER_HEIGHT;
                } else {
                    headers.push((f32::NEG_INFINITY, title));
                }
                group = Some(key);
            }
            rows.push(Row {
                header: SharedString::default(),
                id: entry.id,
                kind: entry.kind as i32,
                brand: entry.brand,
                title: entry.name.as_str().into(),
                subtitle: entry.subtitle.as_str().into(),
            });
            y += ROW_HEIGHT;
        }

        if !self.selected.is_some_and(|id| shown.iter().any(|e| e.id == id)) {
            self.selected = shown.first().map(|e| e.id);
        }
        self.headers = headers;
        self.rows.set_vec(rows);

        let vault = ui.global::<Vault>();
        vault.set_rows_revision(vault.get_rows_revision().wrapping_add(1));
        if to_top {
            vault.set_rows_reset(vault.get_rows_reset().wrapping_add(1));
        }
        vault.set_sort(self.sort as i32);
        vault.set_descending(self.descending);
        self.show_details(ui);
    }

    fn show_details(&self, ui: &AppWindow) {
        let vault = ui.global::<Vault>();
        let entry = self.selected.and_then(|id| self.find(id));
        vault.set_has_details(entry.is_some());
        vault.set_selected_id(self.selected.unwrap_or(-1));
        vault.set_can_edit(self.nav != NAV_TRASH);
        if let Some(entry) = entry {
            vault.set_details(details_of(entry));
        }
    }

    /// Group of the list row at `y` (pixels from the top of the list).
    fn sticky_header(&self, y: f32) -> SharedString {
        let index = self.headers.partition_point(|(offset, _)| *offset <= y);
        self.headers.get(index.saturating_sub(1)).map(|(_, title)| title.clone()).unwrap_or_default()
    }

    fn begin_edit(&mut self, ui: &AppWindow, id: Option<i32>, kind: Kind) {
        let draft = match id.and_then(|id| self.find(id)) {
            Some(entry) => Draft {
                id: Some(entry.id),
                kind: entry.kind,
                name: entry.name.clone(),
                fields: entry.fields.iter().map(|f| FieldData { value: f.value.clone(), ..*f }).collect(),
                notes: entry.notes.clone(),
                group: entry.group,
            },
            None => Draft { id: None, kind, name: String::new(), fields: data::empty_fields(kind), notes: String::new(), group: None },
        };
        let vault = ui.global::<Vault>();
        vault.set_draft_kind(draft.kind as i32);
        vault.set_draft_brand(id.and_then(|id| self.find(id)).map_or(0, |e| e.brand));
        vault.set_draft_title(draft.name.as_str().into());
        vault.set_draft_fields(fields_model(&draft.fields));
        vault.set_draft_notes(draft.notes.as_str().into());
        vault.set_draft_group(draft.group.map_or(0, |g| g as i32 + 1));
        self.draft = Some(draft);
    }

    fn save_draft(&mut self, ui: &AppWindow) {
        let Some(draft) = self.draft.take() else { return };
        let now = SystemTime::now().duration_since(UNIX_EPOCH).map_or(data::NOW, |d| d.as_secs() as i64);
        let subtitle = data::subtitle_of(draft.kind, &draft.fields);
        let name = if draft.name.trim().is_empty() { "Untitled".to_owned() } else { draft.name };
        if let Some(entry) = draft.id.and_then(|id| self.entries.iter_mut().find(|e| e.id == id)) {
            entry.name = name;
            entry.fields = draft.fields;
            entry.subtitle = subtitle;
            entry.notes = draft.notes;
            entry.group = draft.group;
            entry.modified = now;
        } else if draft.id.is_none() {
            let id = self.next_id;
            self.next_id += 1;
            self.entries.push(Entry {
                id,
                kind: draft.kind,
                name,
                subtitle,
                group: draft.group,
                created: now,
                modified: now,
                brand: 0,
                fields: draft.fields,
                notes: draft.notes,
                website: None,
                linked_key: None,
            });
            self.selected = Some(id);
        }
        self.refresh(ui, false);
    }

    fn delete(&mut self, ui: &AppWindow, id: i32) {
        if let Some(index) = self.entries.iter().position(|e| e.id == id) {
            let entry = self.entries.remove(index);
            self.trash.push(entry);
            self.selected = None;
            self.refresh(ui, false);
        }
    }

    fn heading(&self) -> String {
        match self.nav {
            NAV_ALL => "All entries".to_owned(),
            NAV_TRASH => "Deleted".to_owned(),
            NAV_SETTINGS => "Settings".to_owned(),
            nav @ 1..=4 => CATEGORY_NAMES[nav as usize - 1].to_owned(),
            nav => usize::try_from(nav - NAV_FIRST_GROUP).ok().and_then(|g| GROUPS.get(g)).map_or_else(String::new, |g| g.name.to_owned()),
        }
    }
}

fn fields_model(fields: &[FieldData]) -> ModelRc<Field> {
    let fields: Vec<Field> = fields
        .iter()
        .map(|f| Field {
            label: f.label.into(),
            value: f.value.as_str().into(),
            secret: f.secret,
            // PasswordBox shows one dot per character; long secrets are cut to the box anyway.
            masked: "●".repeat(f.value.chars().count().min(24)).into(),
            copy: f.copy,
            mono: f.mono,
        })
        .collect();
    ModelRc::new(VecModel::from(fields))
}

fn details_of(entry: &Entry) -> Details {
    let [prefix, host, suffix] = entry.website.clone().unwrap_or_default();
    let [key_name, key_type] = entry.linked_key.clone().unwrap_or_default();
    let ssh_command = match entry.kind {
        Kind::Host => {
            let value = |i: usize| entry.fields.get(i).map_or("", |f| f.value.as_str());
            format!("ssh -p {} {}@{}", value(1), value(2), value(0))
        }
        _ => String::new(),
    };
    let (group, group_glyph) = entry.group.and_then(|g| GROUPS.get(g)).map_or(("No group", "\u{E8B7}"), |g| (g.name, g.glyph));
    Details {
        id: entry.id,
        kind: entry.kind as i32,
        brand: entry.brand,
        title: entry.name.as_str().into(),
        fields: fields_model(&entry.fields),
        notes: entry.notes.as_str().into(),
        website_prefix: prefix.into(),
        website_host: host.into(),
        website_suffix: suffix.into(),
        key_name: key_name.into(),
        key_type: key_type.into(),
        ssh_command: ssh_command.into(),
        group: group.into(),
        group_glyph: group_glyph.into(),
        modified: data::format_time(entry.modified).into(),
        created: data::format_time(entry.created).into(),
    }
}

/// Connects a `Vault` callback to a method of the state. The window is held weakly,
/// so the callbacks do not keep it alive.
fn main() -> Result<(), slint::PlatformError> {
    // CPU rendering with Skia: no GPU context, no OpenGL/D3D driver loaded into the process.
    slint::BackendSelector::new().backend_name("winit".into()).renderer_name("skia-software".into()).select()?;

    let ui = AppWindow::new()?;
    let state = Rc::new(RefCell::new(State::new()));
    let vault = ui.global::<Vault>();

    vault.set_rows(ModelRc::from(Rc::clone(&state.borrow().rows)));
    vault.set_groups(ModelRc::new(VecModel::from(
        GROUPS.iter().map(|g| NavItem { name: g.name.into(), glyph: g.glyph.into() }).collect::<Vec<_>>(),
    )));
    vault.set_group_options(ModelRc::new(VecModel::from(
        std::iter::once("No group").chain(GROUPS.iter().map(|g| g.name)).map(SharedString::from).collect::<Vec<_>>(),
    )));

    vault.on_navigate({
        let ui = ui.as_weak();
        let state = Rc::clone(&state);
        move |nav| {
            let Some(ui) = ui.upgrade() else { return };
            let mut state = state.borrow_mut();
            state.nav = nav;
            ui.global::<Vault>().set_nav(nav);
            ui.global::<Vault>().set_heading(state.heading().into());
            if nav != NAV_SETTINGS {
                state.selected = None;
                state.refresh(&ui, true);
            }
        }
    });
    vault.on_search({
        let (ui, state) = (ui.as_weak(), Rc::clone(&state));
        move |text| {
            if let Some(ui) = ui.upgrade() {
                let mut state = state.borrow_mut();
                state.search = text.to_lowercase();
                state.refresh(&ui, true);
            }
        }
    });
    vault.on_select({
        let (ui, state) = (ui.as_weak(), Rc::clone(&state));
        move |id| {
            if let Some(ui) = ui.upgrade() {
                let mut state = state.borrow_mut();
                state.selected = Some(id);
                state.show_details(&ui);
            }
        }
    });
    vault.on_sort_by({
        let (ui, state) = (ui.as_weak(), Rc::clone(&state));
        move |sort| {
            if let Some(ui) = ui.upgrade() {
                let mut state = state.borrow_mut();
                state.sort = match sort {
                    0 => SortBy::Name,
                    1 => SortBy::Created,
                    _ => SortBy::Modified,
                };
                state.refresh(&ui, true);
            }
        }
    });
    vault.on_order({
        let (ui, state) = (ui.as_weak(), Rc::clone(&state));
        move |descending| {
            if let Some(ui) = ui.upgrade() {
                let mut state = state.borrow_mut();
                state.descending = descending;
                state.refresh(&ui, true);
            }
        }
    });
    vault.on_delete_entry({
        let (ui, state) = (ui.as_weak(), Rc::clone(&state));
        move |id| {
            if let Some(ui) = ui.upgrade() {
                state.borrow_mut().delete(&ui, id);
            }
        }
    });
    vault.on_begin_edit({
        let (ui, state) = (ui.as_weak(), Rc::clone(&state));
        move |id| {
            if let Some(ui) = ui.upgrade() {
                state.borrow_mut().begin_edit(&ui, Some(id), Kind::Login);
            }
        }
    });
    vault.on_begin_new({
        let (ui, state) = (ui.as_weak(), Rc::clone(&state));
        move |kind| {
            if let Some(ui) = ui.upgrade() {
                state.borrow_mut().begin_edit(&ui, None, Kind::from_index(kind).unwrap_or(Kind::Login));
            }
        }
    });
    vault.on_draft_title_edited({
        let state = Rc::clone(&state);
        move |text| {
            if let Some(draft) = &mut state.borrow_mut().draft {
                draft.name = text.into();
            }
        }
    });
    vault.on_draft_field_edited({
        let state = Rc::clone(&state);
        move |index, text| {
            if let Some(field) = state.borrow_mut().draft.as_mut().and_then(|d| d.fields.get_mut(index as usize)) {
                field.value = text.into();
            }
        }
    });
    vault.on_draft_notes_edited({
        let state = Rc::clone(&state);
        move |text| {
            if let Some(draft) = &mut state.borrow_mut().draft {
                draft.notes = text.into();
            }
        }
    });
    vault.on_draft_group_chosen({
        let state = Rc::clone(&state);
        move |index| {
            if let Some(draft) = &mut state.borrow_mut().draft {
                draft.group = usize::try_from(index - 1).ok();
            }
        }
    });
    vault.on_save_draft({
        let (ui, state) = (ui.as_weak(), Rc::clone(&state));
        move || {
            if let Some(ui) = ui.upgrade() {
                state.borrow_mut().save_draft(&ui);
            }
        }
    });
    vault.on_sticky_header({
        let state = Rc::clone(&state);
        // Called while rendering; the state is never borrowed then, but do not panic if it is.
        move |y, _revision| state.try_borrow().map(|s| s.sticky_header(y)).unwrap_or_default()
    });

    state.borrow_mut().refresh(&ui, true);
    ui.run()
}
