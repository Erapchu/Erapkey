let russian = new URLSearchParams(location.search).get("lang") === "ru";
const text = (english, russianText) => russian ? russianText : english;

const localizedFilters = () => ({
  all: [text("All entries", "Все записи"), "lock"],
  passwords: [text("Passwords", "Пароли"), "key"],
  keys: [text("SSH keys", "SSH-ключи"), "terminal"],
  cards: [text("Bank cards", "Банковские карты"), "card"],
  hosts: [text("Hosts", "Хосты"), "device"],
  work: [text("Work", "Работа"), "folder"],
  vpn: ["VPN", "globe"],
  deleted: [text("Deleted", "Удалённые"), "trash"],
});
const filters = localizedFilters();

const localizedLabels = () => ({
  site: text("Website", "Сайт"),
  username: text("Username", "Имя пользователя"),
  password: text("Password", "Пароль"),
  number: text("Card number", "Номер карты"),
  expires: text("Expiration date", "Срок действия"),
  holder: text("Cardholder", "Держатель карты"),
  hostname: text("Hostname", "Имя хоста"),
  port: text("Port", "Порт"),
  sshKey: text("SSH key", "SSH-ключ"),
  algorithm: text("Algorithm", "Алгоритм"),
  publicKey: text("Public key", "Открытый ключ"),
});
let labels = localizedLabels();

const sampleNames = {
  home: ["Home server", "Домашний сервер"],
  mail: ["Work email", "Рабочая почта"],
  everyday: ["Everyday card", "Повседневная карта"],
  web: ["Web server", "Веб-сервер"],
  vpn: ["VPN gateway", "VPN-шлюз"],
  archive: ["Old forum", "Старый форум"],
};

const home = {
  id: "home", type: "hosts", group: "vpn", month: 10, date: 27,
  subtitle: "root@198.51.100.23",
  fields: { hostname: "198.51.100.23", port: "22", username: "root", sshKey: "home-pc" },
  command: "ssh root@198.51.100.23",
};

const sampleRecords = [
  {
    id: "mail", type: "passwords", group: "work", month: 11, date: 4,
    subtitle: "mail.example.com",
    fields: { site: "https://mail.example.com", username: "demo@example.com", password: "demo-only-7Nk4" },
  },
  {
    id: "everyday", type: "cards", month: 11, date: 3,
    subtitle: "•••• 4242",
    fields: { number: "4242 4242 4242 4242", expires: "12/29", holder: "DEMO USER" },
  },
  {
    id: "web", type: "hosts", group: "work", month: 11, date: 2,
    subtitle: "deploy@203.0.113.10",
    fields: { hostname: "203.0.113.10", port: "22", username: "deploy", sshKey: "work-laptop" },
    command: "ssh deploy@203.0.113.10",
  },
  {
    id: "work-key", type: "keys", group: "work", month: 11, date: 1,
    name: "work-laptop", subtitle: "ssh-ed25519",
    fields: { algorithm: "Ed25519", publicKey: "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIAnKNBS56cQvqy6FV3c8WNUnw0faQXNtb9D3TPMd2NmE demo@work-laptop" },
  },
  home,
  {
    id: "vpn", type: "hosts", group: "vpn", month: 10, date: 25,
    subtitle: "root@192.0.2.44",
    fields: { hostname: "192.0.2.44", port: "22", username: "root", sshKey: "home-pc" },
    command: "ssh root@192.0.2.44",
  },
  {
    id: "archive", type: "passwords", month: 10, date: 19, deleted: true,
    subtitle: "forum.example.com",
    fields: { site: "https://forum.example.com", username: "demo@example.com", password: "demo-only-n6Uz" },
  },
];

const records = sampleRecords.map((record) => ({
  ...record,
  name: record.name ?? text(...sampleNames[record.id]),
  fields: { ...record.fields },
}));
const categories = ["passwords", "keys", "cards", "hosts"];
const groups = ["work", "vpn"];
const fieldSets = {
  passwords: ["site", "username", "password"],
  cards: ["number", "expires", "holder"],
  hosts: ["hostname", "port", "username", "sshKey"],
  keys: ["algorithm", "publicKey"],
};
const icon = (name) => `<svg aria-hidden="true"><use href="../assets/icons.svg#i-${name}"/></svg>`;
const tile = (type) => `<span class="tile ${type}">${icon(filters[type][1])}</span>`;
const escapeHTML = (value) => String(value).replace(/[&<>"']/g, (char) => ({
  "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;",
})[char]);
const filterButton = (key) => `<button type="button" class="nav-item" data-filter="${key}" aria-pressed="false">${icon(filters[key][1])}${escapeHTML(filters[key][0])}</button>`;
const iconButton = (glyph, action, label) => `<button type="button" class="control" data-action="${action}" title="${label}" aria-label="${label}">${icon(glyph)}</button>`;

const sidebar = document.querySelector(".sidebar");
const search = document.querySelector(".search input");
const sorting = document.querySelector(".sort");
const newItem = document.querySelector(".new-item");
const heading = document.querySelector("#heading");
const entries = document.querySelector(".entries");
const details = document.querySelector(".details");
const windowDemo = document.querySelector(".window");
const fallback = document.querySelector(".fallback");
const vault = document.querySelector(".vault");
const settingsView = document.querySelector(".settings-view");
const status = document.querySelector(".status");
const dialog = document.querySelector(".dialog");
const dialogForm = dialog.querySelector("form");
const dialogBody = dialog.querySelector(".dialog-body");
const dialogSubmit = dialog.querySelector(".dialog-submit");
const dialogCancel = dialog.querySelector(".dialog-cancel");
let monthFormat;
let dateFormat;

let activeFilter = "all";
let selected = records.find((record) => record.id === home.id);
let sortMode = "recent";
let nextId = 0;
let statusTimer;
let submitDialog;

function renderChrome() {
  document.documentElement.lang = text("en", "ru");
  document.title = text("Erapkey demo", "Демо Erapkey");
  const screenshot = text("../images/main-concept.png", "../images/main-concept-ru.png");
  fallback.setAttribute("href", screenshot);
  const screenshotImage = fallback.querySelector("img");
  screenshotImage.setAttribute("src", screenshot);
  screenshotImage.alt = text("Erapkey for Windows", "Erapkey для Windows");
  monthFormat = new Intl.DateTimeFormat(document.documentElement.lang, { month: "long", year: "numeric", timeZone: "UTC" });
  dateFormat = new Intl.DateTimeFormat(document.documentElement.lang, { dateStyle: "medium", timeZone: "UTC" });
  sidebar.innerHTML = `
    ${filterButton("all")}
    <div class="nav-title">${text("Categories", "Категории")}</div>
    ${categories.map(filterButton).join("")}
    <div class="nav-title group-heading"><span>${text("Groups", "Группы")}</span>
      ${iconButton("add", "add-group", text("Add group", "Добавить группу"))}</div>
    ${groups.map(filterButton).join("")}
    <div class="nav-bottom">${filterButton("deleted")}
      <button type="button" class="nav-item" data-action="settings" aria-pressed="${!settingsView.hidden}">${icon("settings")}${text("Settings", "Настройки")}</button>
    </div>`;
  search.placeholder = text("Search", "Поиск");
  search.setAttribute("aria-label", search.placeholder);
  sorting.title = text("Sort by", "Сортировка");
  sorting.setAttribute("aria-label", sorting.title);
  sorting.setAttribute("aria-haspopup", "dialog");
  newItem.innerHTML = `${icon("add")}<span>${text("New item", "Новая запись")}</span>`;
  newItem.setAttribute("aria-haspopup", "dialog");
  details.setAttribute("aria-label", text("Entry details", "Сведения о записи"));
}

function setDemoLanguage(language) {
  const nextRussian = language === "ru";
  if (nextRussian === russian) return;
  for (const record of records) {
    const names = sampleNames[record.id];
    if (names && record.name === text(...names)) record.name = names[Number(nextRussian)];
  }
  russian = nextRussian;
  Object.assign(filters, localizedFilters());
  labels = localizedLabels();
  renderChrome();
  renderList();
}

function showSettings(show) {
  settingsView.hidden = !show;
  vault.hidden = show;
  details.hidden = show;
  sidebar.querySelector('[data-action="settings"]').setAttribute("aria-pressed", String(show));
}

const recordDate = (record) => Date.UTC(record.year ?? 2026, record.month, record.date);

function renderList() {
  const query = search.value.trim().toLocaleLowerCase();
  const filtered = records.filter((record) => {
    if (Boolean(record.deleted) !== (activeFilter === "deleted")) return false;
    if (!["all", "deleted", record.type, record.group].includes(activeFilter)) return false;
    return [record.name, record.subtitle, record.fields.username, record.fields.site]
      .some((value) => value?.toLocaleLowerCase().includes(query));
  });
  if (sortMode === "name") {
    filtered.sort((a, b) => a.name.localeCompare(b.name, document.documentElement.lang));
  } else {
    const direction = sortMode === "oldest" ? 1 : -1;
    filtered.sort((a, b) => direction * (recordDate(a) - recordDate(b)));
  }
  if (!filtered.includes(selected)) selected = filtered[0];

  heading.textContent = filters[activeFilter][0];
  for (const button of sidebar.querySelectorAll("[data-filter]")) {
    button.setAttribute("aria-pressed", String(settingsView.hidden && button.dataset.filter === activeFilter));
  }
  sorting.classList.toggle("sort-active", sortMode !== "recent");

  let month;
  entries.innerHTML = filtered.map((record) => {
    const monthLabel = monthFormat.format(recordDate(record));
    const newMonth = sortMode !== "name" && monthLabel !== month;
    month = monthLabel;
    return `
      ${newMonth ? `<div class="entry-group">${monthLabel}</div>` : ""}
      <button type="button" class="entry" data-record="${record.id}" aria-pressed="${record === selected}">
        ${tile(record.type)}<span><strong>${escapeHTML(record.name)}</strong><small>${escapeHTML(record.subtitle)}</small></span>
      </button>`;
  }).join("") || `<p class="empty">${text("No matching entries", "Записи не найдены")}</p>`;
  entries.scrollTop = 0;
  renderDetails();
}

function renderDetails() {
  status.textContent = "";
  details.scrollTop = 0;
  if (!selected) {
    details.innerHTML = `<div class="panel"><p class="empty">${text("Select an entry", "Выберите запись")}</p></div>`;
    return;
  }
  const copy = text("Copy", "Копировать");
  const reveal = text("Show password", "Показать пароль");
  const fieldMarkup = Object.keys(selected.fields).map((field) => {
    if (field === "sshKey") return selected.fields.sshKey ? `
      <div class="field"><span>${labels.sshKey}</span>
        <div class="linked-key">${icon("terminal")}<div>${escapeHTML(selected.fields.sshKey)}<small>ssh-ed25519</small></div></div>
      </div>` : "";
    return `
    <div class="field">
      <label for="field-${field}">${labels[field]}</label>
      <div class="field-value">
        <input id="field-${field}" type="${field === "password" ? "password" : "text"}" readonly>
        ${field === "password" ? `<button type="button" class="reveal" title="${reveal}" aria-label="${reveal}" aria-pressed="false">${icon("eye")}</button>` : ""}
        ${field !== "port" ? `<button type="button" class="copy" data-field="${field}" title="${copy}" aria-label="${copy}: ${labels[field]}">${icon("copy")}</button>` : ""}
      </div>
    </div>`;
  }).join("");
  const date = dateFormat.format(recordDate(selected));
  const group = filters[selected.group];
  details.innerHTML = `<div class="panel">
    <div class="panel-header">
      <h2>${tile(selected.type)}${escapeHTML(selected.name)}</h2>
      ${selected.deleted ? "" :
        iconButton("edit", "edit", text("Edit", "Изменить")) + iconButton("trash", "delete", text("Delete", "Удалить"))}
    </div>
    ${fieldMarkup}
    ${selected.command ? `<div class="entry-actions">
      <button type="button" class="connect control primary" data-action="connect">${icon("terminal")}${text("Connect", "Подключиться")}</button>
      <button type="button" class="copy-command">${icon("copy")}${text("Copy SSH command", "Копировать команду SSH")}</button>
    </div>` : ""}
    ${selected.deleted ? `<button type="button" class="control" data-action="restore">${text("Restore", "Восстановить")}</button>` : ""}
    <p class="group">${text("Group", "Группа")}: ${group ? `${icon(group[1])} ${escapeHTML(group[0])}` : "—"}</p>
    <p class="metadata">${text("Modified", "Изменено")}: ${date}</p>
    <p class="metadata">${text("Created", "Создано")}: ${dateFormat.format(selected.created ?? recordDate(selected))}</p>
  </div>`;
  for (const [field, value] of Object.entries(selected.fields)) {
    const input = document.getElementById(`field-${field}`);
    if (input) input.value = value;
  }
}

async function copyValue(value, input) {
  clearTimeout(statusTimer);
  try {
    await navigator.clipboard.writeText(value);
    status.textContent = text("Copied", "Скопировано");
    statusTimer = setTimeout(() => { status.textContent = ""; }, 2000);
  } catch {
    if (input && input.type !== "password") {
      input.focus();
      input.select();
      status.textContent = text("Press Ctrl+C to copy", "Нажмите Ctrl+C для копирования");
    } else {
      status.textContent = text("Clipboard unavailable in this browser", "Буфер обмена недоступен в этом браузере");
    }
  }
}

function openDialog(title, body, submitLabel, onSubmit) {
  dialog.querySelector("h2").textContent = title;
  dialogBody.innerHTML = body;
  dialogCancel.textContent = text("Cancel", "Отмена");
  dialogSubmit.textContent = submitLabel;
  submitDialog = onSubmit;
  dialog.showModal();
}

dialogForm.addEventListener("submit", (event) => {
  event.preventDefault();
  if (submitDialog(new FormData(dialogForm)) !== false) dialog.close();
});
dialogCancel.addEventListener("click", () => dialog.close());

const option = (value, label) => `<option value="${value}">${escapeHTML(label)}</option>`;
const sortLabels = () => ({
  recent: text("Newest first", "Сначала новые"),
  oldest: text("Oldest first", "Сначала старые"),
  name: text("Name", "Имя"),
});
const sortOptions = () => Object.entries(sortLabels()).map(([key, label]) => option(key, label)).join("");

function openSorting() {
  openDialog(sorting.title, `<label for="order">${sorting.title}</label><select id="order" name="order">${sortOptions()}</select>`, text("Save", "Сохранить"), (form) => {
    sortMode = form.get("order");
    renderList();
  });
  dialogForm.elements.order.value = sortMode;
}

function openGroupEditor() {
  const label = text("Group name", "Название группы");
  openDialog(text("Add group", "Добавить группу"), `<label for="group-name">${label}</label><input id="group-name" name="name" required maxlength="45" autofocus>`, text("Add", "Добавить"), (form) => {
    const name = form.get("name").trim();
    const input = dialogForm.elements.name;
    if (!name || groups.some((key) => filters[key][0].toLocaleLowerCase() === name.toLocaleLowerCase())) {
      input.setCustomValidity(text("Enter a unique group name", "Введите уникальное название группы"));
      input.reportValidity();
      return false;
    }
    const key = `group-${++nextId}`;
    filters[key] = [name, "folder"];
    groups.push(key);
    sidebar.querySelector(".nav-bottom").insertAdjacentHTML("beforebegin", filterButton(key));
    activeFilter = key;
    search.value = "";
    renderList();
  });
  dialogForm.elements.name.addEventListener("input", (event) => event.target.setCustomValidity(""));
}

function openEntryEditor(record) {
  const nameLabel = text("Name", "Название");
  const typeLabel = text("Type", "Тип");
  const groupLabel = text("Group", "Группа");
  const initialType = record?.type ?? (categories.includes(activeFilter) ? activeFilter : categories[0]);
  const typeMarkup = record ? "" : `<label for="entry-type">${typeLabel}</label>
    <select id="entry-type" name="type">${categories.map((type) => option(type, filters[type][0])).join("")}</select>`;
  openDialog(record ? text("Edit entry", "Изменить запись") : text("New item", "Новая запись"), `
    ${typeMarkup}
    <label for="entry-name">${nameLabel}</label><input id="entry-name" name="name" required maxlength="100" autofocus>
    <div class="editor-fields"></div>
    <label for="entry-group">${groupLabel}</label>
    <select id="entry-group" name="group">${option("", "—")}${groups.map((key) => option(key, filters[key][0])).join("")}</select>`,
    text("Save", "Сохранить"), (form) => {
      const name = form.get("name").trim();
      if (!name) {
        dialogForm.elements.name.setCustomValidity(text("Enter a name", "Введите название"));
        dialogForm.elements.name.reportValidity();
        return false;
      }
      const type = record?.type ?? form.get("type");
      const fields = Object.fromEntries(fieldSets[type].map((field) => [field, form.get(field)]));
      const date = new Date();
      const updated = {
        type, name, fields, group: form.get("group") || undefined,
        year: date.getFullYear(), month: date.getMonth(), date: date.getDate(),
      };
      if (type === "hosts" && fields.hostname) {
        const address = fields.username ? `${fields.username}@${fields.hostname}` : fields.hostname;
        const port = fields.port && Number(fields.port) !== 22 ? `-p ${Number(fields.port)} ` : "";
        updated.command = `ssh ${port}${address}`;
        updated.subtitle = address;
      } else {
        updated.subtitle = fields.site?.replace(/^https?:\/\//i, "") || fields.username || fields.algorithm ||
          (fields.number ? `•••• ${fields.number.slice(-4)}` : "—");
      }
      if (record) {
        Object.assign(record, updated, { command: updated.command, created: record.created ?? recordDate(record) });
        selected = record;
      } else {
        selected = { ...updated, id: `entry-${++nextId}` };
        records.push(selected);
      }
      search.value = "";
      if (activeFilter !== "all" && ![selected.type, selected.group].includes(activeFilter)) activeFilter = "all";
      renderList();
      entries.querySelector('[aria-pressed="true"]')?.scrollIntoView({ block: "nearest" });
    });

  function showEditorFields(type) {
    const rules = {
      hostname: 'pattern="[a-zA-Z0-9][a-zA-Z0-9.:%_\\-]*" required',
      username: type === "hosts" ? 'pattern="[a-zA-Z0-9_][a-zA-Z0-9_.\\-]*"' : "",
      port: 'min="1" max="65535"',
    };
    dialogBody.querySelector(".editor-fields").innerHTML = fieldSets[type].map((field) => `
      <label for="edit-${field}">${labels[field]}</label>
      <input id="edit-${field}" type="${field === "password" ? "password" : field === "port" ? "number" : "text"}"
        name="${field}" autocomplete="off" ${rules[field] ?? ""}>`).join("");
    for (const field of fieldSets[type]) {
      dialogForm.elements[field].value = record?.fields[field] ?? (field === "port" ? "22" : "");
    }
  }

  const typeSelect = dialogForm.elements.type;
  if (typeSelect) {
    typeSelect.value = initialType;
    typeSelect.addEventListener("change", () => showEditorFields(typeSelect.value));
  }
  showEditorFields(initialType);
  dialogForm.elements.name.value = record?.name ?? "";
  dialogForm.elements.name.addEventListener("input", (event) => event.target.setCustomValidity(""));
  dialogForm.elements.group.value = record?.group ?? (groups.includes(activeFilter) ? activeFilter : "");
}

sidebar.addEventListener("click", (event) => {
  const control = event.target.closest("[data-action]");
  if (control?.dataset.action === "add-group") {
    showSettings(false);
    openGroupEditor();
    return;
  }
  if (control?.dataset.action === "settings") {
    showSettings(true);
    sidebar.querySelector('[data-filter][aria-pressed="true"]')?.setAttribute("aria-pressed", "false");
    renderSettings();
    return;
  }
  const button = event.target.closest("[data-filter]");
  if (!button) return;
  showSettings(false);
  activeFilter = button.dataset.filter;
  renderList();
});
search.addEventListener("input", renderList);
sorting.addEventListener("click", openSorting);
newItem.addEventListener("click", () => openEntryEditor());
entries.addEventListener("click", (event) => {
  const button = event.target.closest("[data-record]");
  if (!button) return;
  entries.querySelector('[aria-pressed="true"]')?.setAttribute("aria-pressed", "false");
  button.setAttribute("aria-pressed", "true");
  selected = records.find((record) => record.id === button.dataset.record);
  renderDetails();
});
details.addEventListener("click", (event) => {
  const button = event.target.closest("button");
  if (!button || !selected) return;
  const action = button.dataset.action;
  if (action === "edit") {
    openEntryEditor(selected);
  } else if (action === "delete") {
    const record = selected;
    openDialog(text("Delete entry?", "Удалить запись?"),
      `<p>${escapeHTML(record.name)}</p><p>${text("You can restore this entry from Deleted.", "Запись можно восстановить из раздела «Удалённые».")}</p>`,
      text("Delete", "Удалить"), () => {
        record.deleted = true;
        renderList();
      });
  } else if (action === "restore") {
    selected.deleted = false;
    activeFilter = "all";
    search.value = "";
    renderList();
  } else if (action === "connect") {
    const command = selected.command;
    openDialog(text("SSH connection", "Подключение по SSH"),
      `<p>${text("In the demo, you can copy the command.", "В демо можно скопировать команду.")}</p><code class="dialog-command">${escapeHTML(command)}</code>`,
      text("Copy command", "Копировать команду"), () => copyValue(command));
  } else if (button.classList.contains("reveal")) {
    const input = document.getElementById("field-password");
    const wasHidden = input.type === "password";
    input.type = wasHidden ? "text" : "password";
    button.setAttribute("aria-pressed", String(wasHidden));
    button.title = wasHidden ? text("Hide password", "Скрыть пароль") : text("Show password", "Показать пароль");
    button.setAttribute("aria-label", button.title);
  } else if (button.dataset.field) {
    copyValue(selected.fields[button.dataset.field], document.getElementById(`field-${button.dataset.field}`));
  } else if (button.classList.contains("copy-command")) {
    copyValue(selected.command);
  }
});

const renderSettings = setupSettingsPreview(settingsView, { text, icon, option, onLanguageChange: setDemoLanguage });
const narrowPreview = matchMedia("(max-width: 720px), (hover: none) and (pointer: coarse)");
narrowPreview.addEventListener("change", (event) => {
  if (event.matches && dialog.open) dialog.close();
});
renderChrome();
renderList();
document.documentElement.classList.add("demo-ready");
windowDemo.hidden = false;
