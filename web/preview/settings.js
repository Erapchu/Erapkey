function setupSettingsPreview(view, { text, icon, option, onLanguageChange }) {
  const state = {
    language: text("en", "ru"),
    theme: "dark",
    animations: true,
    quickAccess: false,
    shortcut: "Ctrl+Alt+P",
    idle: "5",
    lockWithWindows: true,
    windowsHello: false,
    sshAgent: false,
    browserExtension: false,
    automaticUpdates: true,
  };
  const systemTheme = matchMedia("(prefers-color-scheme: dark)");
  const signedIn = new Set();
  let page = "settings";

  function applyTheme() {
    document.documentElement.dataset.theme = state.theme === "system"
      ? (systemTheme.matches ? "dark" : "light")
      : state.theme;
  }
  systemTheme.addEventListener("change", applyTheme);

  const toggle = (id, label) => `<label class="settings-switch" for="setting-${id}">
    <span data-switch-state aria-hidden="true">${state[id] ? text("On", "Вкл.") : text("Off", "Выкл.")}</span>
    <input type="checkbox" role="switch" id="setting-${id}" data-setting="${id}" aria-label="${label}" ${state[id] ? "checked" : ""}>
  </label>`;
  const select = (id, label, options) => `<select id="setting-${id}" data-setting="${id}" aria-label="${label}">
    ${options.map(([value, name]) => option(value, name)).join("")}
  </select>`;
  const row = (title, control, glyph = "", description = "") => `<div class="setting-row">
    ${glyph ? icon(glyph) : ""}
    <span class="setting-copy"><strong>${title}</strong>${description ? `<small>${description}</small>` : ""}</span>
    ${control}
  </div>`;
  const link = (key, title, glyph, description = "") => `<button type="button" class="setting-row setting-link" data-page="${key}">
    ${icon(glyph)}<span class="setting-copy"><strong>${title}</strong>${description ? `<small>${description}</small>` : ""}</span>
    ${icon("chevron")}
  </button>`;

  function render(focusHeading = false) {
    const titles = {
      settings: text("Settings", "Настройки"),
      appearance: text("Appearance", "Оформление"),
      security: text("Security", "Безопасность"),
      cloud: text("Cloud sync", "Синхронизация"),
      about: text("About", "О программе"),
    };
    const quickAccess = text("Quick-access popup", "Окно быстрого доступа");
    const version = text("Version 2.0.21", "Версия 2.0.21");
    const switchRow = (id, title) => row(title, toggle(id, title));
    const selectRow = (id, title, options, glyph) => row(title, select(id, title, options), glyph);
    const languages = [["system", text("System", "Системный")], ["en", "English"], ["ru", "Русский"]];
    const themes = [["system", text("System", "Системная")], ["light", text("Light", "Светлая")], ["dark", text("Dark", "Тёмная")]];
    const timeouts = [
      ["off", text("Off", "Выкл.")],
      ...[5, 10, 15, 30].map((minutes) => [String(minutes), text(`${minutes} min`, `${minutes} мин`)]),
      ["60", text("1 hour", "1 час")], ["120", text("2 hours", "2 часа")],
    ];
    let rows;

    switch (page) {
      case "appearance":
        rows = selectRow("theme", text("Theme", "Тема"), themes)
          + switchRow("animations", text("Animations", "Анимации"));
        break;
      case "security":
        rows = selectRow("idle", text("Lock after inactivity", "Блокировка при бездействии"), timeouts)
          + switchRow("lockWithWindows", text("Lock when Windows locks", "Блокировать вместе с Windows"))
          + switchRow("windowsHello", text("Unlock with Windows Hello", "Разблокировка через Windows Hello"))
          + switchRow("sshAgent", text("SSH agent", "SSH-агент"))
          + switchRow("browserExtension", text("Browser extension", "Расширение для браузера"));
        break;
      case "cloud":
        rows = [["google", "Google Drive"], ["yandex", text("Yandex Disk", "Яндекс Диск")]].map(([id, name]) => row(
          name,
          `<button type="button" class="control" data-provider="${id}">${signedIn.has(id) ? text("Sign out", "Выйти") : text("Try sign-in", "Попробовать вход")}</button>`,
          "cloud",
          signedIn.has(id) ? text("Demo account", "Демонстрационная учётная запись") : text("Signed out", "Вход не выполнен"),
        )).join("");
        break;
      case "about":
        rows = row("Erapkey", '<a href="https://github.com/Erapchu/Erapkey" target="_blank" rel="noopener">GitHub</a>', "info", version)
          + switchRow("automaticUpdates", text("Check for updates automatically", "Автоматически проверять обновления"));
        break;
      default:
        rows = link("appearance", titles.appearance, "brush")
          + selectRow("language", text("Language", "Язык"), languages, "globe")
          + link("security", titles.security, "lock")
          + link("cloud", titles.cloud, "cloud", text("Google Drive and Yandex Disk", "Google Диск и Яндекс Диск"))
          + `<div class="setting-block">
            ${row(quickAccess, toggle("quickAccess", quickAccess), "keyboard")}
            <p>${text("A shortcut opens a list of logins so you can choose one for the active window.",
              "Сочетание клавиш открывает список логинов для активного окна.")}</p>
            <div class="shortcut" ${state.quickAccess ? "" : "hidden"}>
              ${selectRow("shortcut", text("Shortcut", "Сочетание клавиш"), [
                ["Ctrl+Alt+P", "Ctrl+Alt+P"], ["Ctrl+Shift+P", "Ctrl+Shift+P"], ["none", text("None", "Без сочетания")],
              ])}
            </div>
          </div>`
          + link("about", titles.about, "info", version);
    }

    view.innerHTML = `<div class="settings-header">
      ${page === "settings" ? "" : `<button type="button" class="control" data-page="settings" aria-label="${text("Back to Settings", "Назад к настройкам")}">${icon("back")}</button>`}
      <h1 id="settings-heading" tabindex="-1">${titles[page]}</h1>
    </div>
    <div class="settings-rows">${rows}</div>`;
    for (const control of view.querySelectorAll("select[data-setting]")) {
      control.value = state[control.dataset.setting];
    }
    if (focusHeading) {
      view.scrollTop = 0;
      view.querySelector("h1").focus({ preventScroll: true });
    }
  }

  view.addEventListener("click", (event) => {
    const button = event.target.closest("button");
    if (!button) return;
    if (button.dataset.page) {
      page = button.dataset.page;
      render(true);
    } else if (button.dataset.provider) {
      const { provider } = button.dataset;
      if (!signedIn.delete(provider)) signedIn.add(provider);
      render();
      view.querySelector(`[data-provider="${provider}"]`).focus();
    }
  });

  view.addEventListener("change", (event) => {
    const control = event.target;
    const key = control.dataset.setting;
    if (!key) return;
    state[key] = control.type === "checkbox" ? control.checked : control.value;
    if (control.type === "checkbox") {
      control.previousElementSibling.textContent = control.checked ? text("On", "Вкл.") : text("Off", "Выкл.");
    }
    if (key === "language") {
      const language = control.value === "system" ? navigator.language.split("-")[0] : control.value;
      onLanguageChange(language);
      render();
      view.querySelector("#setting-language").focus();
    } else if (key === "theme") {
      applyTheme();
    } else if (key === "animations") {
      document.documentElement.classList.toggle("no-demo-motion", !control.checked);
    } else if (key === "quickAccess") {
      view.querySelector(".shortcut").hidden = !control.checked;
    }
  });

  return () => {
    page = "settings";
    render(true);
  };
}
