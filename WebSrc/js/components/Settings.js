import {
    KEYBIND_DEFINITIONS,
    DEFAULT_KEYBINDS,
    getKeybinds,
    saveKeybindsLocal,
    formatChordFromEvent,
    findKeybindConflict,
    normalizeKeybinds
} from '../utils/keybinds.js';
import { escapeHtml, escapeAttr } from '../utils/htmlSafe.js';
import { DEFAULT_UI_THEME } from '../themes/registry.js';
import { applyUiTheme, getThemeOptionsForSettings, getRegisteredUserThemes, isUserThemeId } from '../utils/themeManager.js';
import {
    CONFIG_EDITOR_FONT_FAMILIES,
    CONFIG_EDITOR_FONT_MIN,
    CONFIG_EDITOR_FONT_MAX,
    clampConfigEditorFontSize,
    normalizeConfigEditorFontFamily,
    configEditorFontFamilyLabel,
    getConfigEditorFont
} from '../utils/configEditorFont.js';

const LANGUAGES = [
    ['en-US', 'English'], ['fr-FR', 'Français'], ['de-DE', 'Deutsch'], ['es-ES', 'Español'],
    ['it-IT', 'Italiano'], ['pl-PL', 'Polski'], ['ru-RU', 'Русский'], ['zh-CN', '简体中文'],
    ['zh-TW', '繁體中文'], ['ja-JP', '日本語'], ['ko-KR', '한국어'], ['pt-BR', 'Português (Brasil)']
];

const toggle = (key, id, labelKey) => ({ type: 'toggle', key, id, labelKey, descKey: `${labelKey}_desc` });
const path = (key, id, labelKey, descKey, target, picker = 'folder') => ({ type: 'path', key, id, labelKey, descKey, target, picker });
const action = (name, labelKey, descKey, icon, extra = {}) => ({ type: 'action', name, labelKey, descKey, icon, ...extra });

const PAGES = [
    {
        id: 'preferences', labelKey: 'manager_preferences', icon: 'sliders-horizontal',
        sections: [
            { id: 'appearance', labelKey: 'settings_sub_appearance', items: [
                toggle('uiAnimations', 'animations-toggle', 'ui_animations'),
                toggle('platformBadgeGlow', 'platform-glow-toggle', 'platform_badge_glow'),
                toggle('hideKofi', 'hide-kofi-toggle', 'hide_kofi')
            ] },
            { id: 'windows', labelKey: 'settings_sub_windows', items: [
                toggle('minimizeToTray', 'tray-toggle', 'minimize_to_tray'),
                toggle('logsPopoutReopenOnLaunch', 'logs-reopen-toggle', 'logs_popout_reopen'),
                toggle('logsPopoutKeepOpen', 'logs-keep-open-toggle', 'logs_popout_keep_open')
            ] },
            { id: 'mods', labelKey: 'settings_sub_mods', items: [
                {
                    type: 'select', key: 'importModPlacement', id: 'import-mod-placement-select',
                    labelKey: 'import_mod_placement_label', descKey: 'import_mod_placement_desc',
                    options: () => ['top', 'bottom', 'random'].map(v => [v, window._t(`import_mod_placement_${v}`)])
                },
                toggle('useNexusPageNames', 'nexus-page-names-toggle', 'use_nexus_page_names'),
                toggle('ignoreArchiveIniFiles', 'ignore-archive-ini-toggle', 'ignore_archive_ini'),
                toggle('autoForceDeploy', 'auto-force-toggle', 'auto_conflict_override'),
                toggle('confirmBeforeDeleteMod', 'confirm-delete-mod-toggle', 'confirm_before_delete_mod')
            ] },
            { id: 'updates', labelKey: 'settings_sub_updates', items: [
                toggle('confirmBeforeRemoveOldModOnUpdate', 'confirm-remove-old-mod-toggle', 'confirm_before_remove_old_mod_on_update'),
                toggle('updateModsInAllPresets', 'update-all-presets-toggle', 'update_mods_in_all_presets')
            ] },
            { id: 'game', labelKey: 'settings_sub_game', items: [
                toggle('virtualModMode', 'virtual-mod-mode-toggle', 'virtual_mod_mode'),
                toggle('syncPlatforms', 'sync-platforms-toggle', 'sync_platforms'),
                {
                    type: 'select', key: 'archiveKeyName', id: 'archive-key-select',
                    labelKey: 'archive_key_label', descKey: 'archive_key_desc',
                    options: () => [
                        ['auto', window._t('archive_key_auto')],
                        ['sResourceArchive2List', 'sResourceArchive2List'],
                        ['sResourceIndexFileList', 'sResourceIndexFileList']
                    ]
                }
            ] },
            { id: 'editor', labelKey: 'settings_sub_editor', items: [
                {
                    type: 'select', key: 'configEditorFontFamily', id: 'config-editor-font-family',
                    labelKey: 'config_editor_font_family', descKey: 'config_editor_font_family_desc',
                    options: () => CONFIG_EDITOR_FONT_FAMILIES.map(f => [f.id, configEditorFontFamilyLabel(f)])
                },
                {
                    type: 'number', key: 'configEditorFontSize', id: 'config-editor-font-size',
                    labelKey: 'config_editor_font_size', descKey: 'config_editor_font_size_desc'
                },
                toggle('configEditorSpellCheck', 'config-spellcheck-toggle', 'config_editor_spellcheck'),
                toggle('configEditorKeepOpen', 'config-keep-open-toggle', 'config_editor_keep_open')
            ] }
        ]
    },
    {
        id: 'paths', labelKey: 'install_paths', icon: 'map-pin', flat: true,
        sections: [
            { id: 'folders', labelKey: 'settings_group_folders', items: [
                path('gamePath', 'game-path-input', 'game_path', 'game_path_placeholder', 'game'),
                path('ptsGamePath', 'pts-game-path-input', 'pts_game_path', 'pts_game_path_desc', 'ptsGame'),
                path('documentsPath', 'docs-path-input', 'documents_path', 'docs_path_placeholder', 'docs'),
                path('localAppDataPath', 'local-appdata-path-input', 'local_appdata_path', 'local_appdata_path_placeholder', 'localAppData'),
                path('stringsPath', 'strings-path-input', 'strings_path', 'strings_path_placeholder', 'strings'),
                path('ptsStringsPath', 'pts-strings-path-input', 'pts_strings_path', 'pts_strings_path_desc', 'ptsStrings')
            ] },
            { id: 'tools', labelKey: 'settings_group_tools', items: [
                path('sevenZipPath', 'seven-zip-path-input', 'seven_zip_path', 'seven_zip_path_placeholder', 'sevenZipExe', 'file'),
                path('rarExtractorPath', 'rar-tool-path-input', 'rar_tool_path', 'rar_tool_path_placeholder', 'rarToolExe', 'file')
            ] }
        ]
    },
    {
        id: 'nxm', labelKey: 'nxm_proxy', icon: 'waypoints', flat: true,
        sections: [
            { id: 'nxm-proxy', labelKey: 'nxm_proxy', items: [toggle('nxmProxyEnabled', 'nxm-proxy-toggle', 'nxm_proxy_enable')] },
            { id: 'nxm-apps', labelKey: 'nxm_apps', needs: 'nxmProxyEnabled', items: [{ type: 'nxm-apps', labelKey: 'nxm_apps', descKey: 'nxm_apps_desc' }] },
            { id: 'nxm-games', labelKey: 'nxm_games', needs: 'nxmProxyEnabled', items: [{ type: 'nxm-games', labelKey: 'nxm_games', descKey: 'nxm_games_desc' }] }
        ]
    },
    {
        id: 'keybinds', labelKey: 'shortcuts_hint_title', icon: 'keyboard', flat: true,
        sections: [
            { id: 'keys', labelKey: 'shortcuts_hint_title', items: KEYBIND_DEFINITIONS.map(d => ({ type: 'keybind', bind: d.id, labelKey: d.labelKey })) }
        ]
    },
    {
        id: 'advanced', labelKey: 'advanced_maintenance', icon: 'wrench',
        menu: [['backups', 'settings_sub_backups'], ['transfer', 'settings_sub_transfer']],
        sections: [
            { id: 'create', menu: 'backups', labelKey: 'settings_group_create_backups', items: [
                action('backup-all', 'backup_all', 'backup_all_desc', 'layers'),
                action('backup-ini', 'backup_inis', 'backup_inis_desc', 'copy'),
                action('backup-mods', 'backup_mods', 'backup_mods_desc', 'archive'),
                action('backup-configs', 'backup_configs', 'backup_configs_desc', 'file-text')
            ] },
            { id: 'restore', menu: 'backups', labelKey: 'backups_panel_title', items: [
                { type: 'backups', labelKey: 'backups_panel_title', descKey: 'backups_panel_desc' }
            ] },
            { id: 'cleanup', menu: 'backups', labelKey: 'settings_group_cleanup', items: [
                action('clear-cache', 'clear_cache', 'clear_cache_desc', 'eraser'),
                action('reset-config', 'reset_config', 'reset_config_desc', 'history', { danger: true }),
                action('delete-all-backups', 'delete_all_backups', 'delete_all_backups_desc', 'trash-2', { danger: true, buttonKey: 'settings_delete_all' })
            ] },
            { id: 'transfer', labelKey: 'settings_sub_transfer', items: [
                action('transfer-to-other', 'transfer_mods_to_other', 'transfer_mods_to_other_desc', 'upload', { buttonKey: 'transfer_mods_ok' }),
                action('transfer-from-other', 'transfer_mods_from_other', 'transfer_mods_from_other_desc', 'download', { buttonKey: 'settings_import_mods' })
            ] }
        ]
    }
];

const TOP_BAR = {
    id: 'top', labelKey: 'settings_top_bar',
    sections: [
        { id: 'top', labelKey: 'settings_top_bar', items: [
            { type: 'select', key: 'language', id: 'settings-search-language', labelKey: 'ui_language_label', options: () => LANGUAGES },
            { type: 'theme', key: 'uiTheme', id: 'settings-search-theme', labelKey: 'ui_theme_label' },
            { type: 'nexus', labelKey: 'nexus_connection' }
        ] }
    ]
};

const THEME_ACTIONS = [
    ['theme-creator', 'palette', 'theme_creator'],
    ['theme-import', 'download', 'theme_import'],
    ['theme-folder', 'folder-open', 'theme_open_folder'],
    ['theme-reload', 'refresh-cw', 'theme_reload']
];

const HOST_DEFAULTS = {
    language: 'en-US',
    minimizeToTray: false,
    uiAnimations: true,
    hideKofi: false,
    platformBadgeGlow: true,
    syncPlatforms: true,
    autoForceDeploy: false,
    ignoreArchiveIniFiles: false,
    virtualModMode: false,
    configEditorSpellCheck: false,
    configEditorKeepOpen: true,
    confirmBeforeDeleteMod: false,
    useNexusPageNames: true,
    confirmBeforeRemoveOldModOnUpdate: false,
    updateModsInAllPresets: false,
    logsPopoutReopenOnLaunch: true,
    logsPopoutKeepOpen: false,
    importModPlacement: 'top',
    archiveKeyName: 'auto',
    nxmProxyEnabled: true,
    nxmProxy: { apps: [], games: [], everythingElse: '' }
};

const TABLE_TYPES = ['backups', 'nxm-apps', 'nxm-games'];

const ALL_ITEMS = [TOP_BAR, ...PAGES].flatMap(page =>
    page.sections.flatMap(section => section.items.map(item => ({ item, section, page }))));
const PATH_ITEMS = ALL_ITEMS.map(x => x.item).filter(item => item.type === 'path');
const PLATFORM_PATH_KEYS = new Set(['gamePath', 'documentsPath', 'localAppDataPath', 'stringsPath']);
const LIVE_PREVIEW_KEYS = ['uiAnimations', 'hideKofi', 'platformBadgeGlow'];
const NEW_BACKUP_MS = 5 * 60 * 1000;

const pageById = (id) => PAGES.find(p => p.id === id) || PAGES[0];
const menuOf = (page) => page.flat ? [] : page.menu || page.sections.map(s => [s.id, s.labelKey]);
const subOf = (page, section) => page.flat ? '' : section.menu || section.id;
const label = (key) => String(window._t(key) ?? '').replace(/[\s:：]+$/, '');
const desc = (key) => {
    const text = key ? window._t(key) : '';
    return text && text !== key ? text : '';
};
const same = (a, b) => a === b || (typeof a === 'object' && JSON.stringify(a) === JSON.stringify(b));
const icon = (name) => `<i data-lucide="${name}"></i>`;
const optionsHtml = (options, value) => options.map(([v, text]) =>
    `<option value="${escapeAttr(v)}" ${v === value ? 'selected' : ''}>${escapeHtml(text)}</option>`).join('');

export class Settings {
    constructor() {
        this.activeTab = 'preferences';
        this.activeSub = '';
        this.searchQuery = '';
        this.openPages = new Set(['preferences']);
        this.searchClosedPages = new Set();
        this.backups = [];
        this.backupListFilter = null;
        this.backupSearchQuery = '';
        this.backupPreview = null;
        this.backupPreviewId = null;
        this.backupPreviewLoading = false;
        this._backupsLoaded = false;
        this._backupBaseline = null;
        this._newBackups = new Map();
        this._draft = {};
        this._savedDraft = null;
        this._keybindDraft = null;
        this._keybindCaptureAbort = null;
    }

    _managerSettings() {
        return window.app?.realData?.managerSettings || {};
    }

    _hostValue(key, ms) {
        if (key === 'configEditorFontSize') return getConfigEditorFont(ms).size;
        if (key === 'configEditorFontFamily') return getConfigEditorFont(ms).family;
        return ms?.[key] ?? HOST_DEFAULTS[key] ?? '';
    }

    _value(key, ms) {
        return key in this._draft ? this._draft[key] : this._hostValue(key, ms);
    }

    _themeState(ms) {
        const options = getThemeOptionsForSettings(ms, { followApplied: true });
        const id = options.find(o => o.selected)?.id || '';
        const saved = ms?.uiTheme || DEFAULT_UI_THEME;
        return { options, id, unsaved: !!id && id !== saved && options.some(o => o.id === saved) };
    }

    _themeOptions(ms) {
        return this._themeState(ms).options.map(o => [o.id, o.isUser ? o.displayName || o.id : window._t(o.labelKey)]);
    }

    _unsavedCount(ms) {
        const bindings = this._keybindDraft || getKeybinds(ms);
        const saved = normalizeKeybinds(ms?.keybinds);
        return Object.keys(this._draft).length
            + KEYBIND_DEFINITIONS.filter(d => bindings[d.id] !== saved[d.id]).length
            + (this._themeState(ms).unsaved ? 1 : 0);
    }

    _syncDraft(data) {
        const ms = data?.managerSettings || {};
        const last = this._lastAppliedManagerSettings;
        const platformChanged = this._lastAppliedPlatform !== undefined && data?.platform !== this._lastAppliedPlatform;

        for (const [key, value] of Object.entries(this._draft)) {
            const host = this._hostValue(key, ms);
            const picked = last && PATH_ITEMS.some(p => p.key === key) && this._hostValue(key, last) !== host;
            const otherPlatform = platformChanged && PLATFORM_PATH_KEYS.has(key);
            const saved = this._savedDraft && this._savedDraft[key] === value;
            if (same(value, host) || picked || otherPlatform || saved) delete this._draft[key];
        }

        this._savedDraft = null;
        this._lastAppliedManagerSettings = { ...ms };
        this._lastAppliedPlatform = data?.platform;
        return platformChanged;
    }

    _applyLiveOverrides() {
        if (!window.app) return;
        window.app._liveSettingOverrides = Object.fromEntries(
            LIVE_PREVIEW_KEYS.filter(k => k in this._draft).map(k => [k, this._draft[k]]));
        window.app.applyLiveUiSettings?.();
    }

    _edit(key, value) {
        const ms = this._managerSettings();
        if (key === 'uiTheme') {
            applyUiTheme(value);
        } else if (key === 'ignoreArchiveIniFiles') {
            ms[key] = value;
            window.chrome.webview.postMessage({ type: 'UPDATE_SETTING', key, value });
        } else if (same(value, this._hostValue(key, ms))) {
            delete this._draft[key];
        } else {
            this._draft[key] = value;
        }
        if (LIVE_PREVIEW_KEYS.includes(key)) this._applyLiveOverrides();
        this._updateSaveButton();
    }

    saveSettings() {
        const ms = this._managerSettings();
        const settings = { ...this._draft };
        const theme = this._themeState(ms);
        if (theme.unsaved) settings.uiTheme = theme.id;
        settings.keybinds = this._keybindDraft || getKeybinds(ms);
        saveKeybindsLocal(settings.keybinds);
        this._savedDraft = { ...this._draft };
        window.chrome.webview.postMessage({ type: 'SAVE_MANAGER_SETTINGS', settings });
        if (window.app) {
            Object.assign(ms, window.app._liveSettingOverrides || {});
            window.app._liveSettingOverrides = {};
            window.app.applyLiveUiSettings();
        }
    }

    _searchWords() {
        return this.searchQuery.toLowerCase().split(/\s+/).filter(Boolean);
    }

    _itemText(item, ms) {
        const text = { label: label(item.labelKey), desc: desc(item.descKey), extra: '' };
        if (item.type === 'select') text.extra = item.options().map(o => o[1]).join(' ');
        if (item.type === 'theme') text.extra = [...THEME_ACTIONS.map(a => window._t(a[2])), ...this._themeOptions(ms).map(o => o[1])].join(' ');
        if (item.type === 'nexus') {
            text.desc = window._t(ms?.nexusLoggedIn ? 'nexus_connected_desc' : 'nexus_login_sso_hint');
            text.extra = window._t(ms?.nexusLoggedIn ? 'nexus_logout' : 'nexus_login');
        }
        if (item.buttonKey) text.extra = window._t(item.buttonKey);
        return text;
    }

    _searchHits(ms) {
        const words = this._searchWords();
        if (!words.length) return [];
        return ALL_ITEMS
            .map(entry => ({ ...entry, text: this._itemText(entry.item, ms) }))
            .filter(({ text, section, page }) => {
                const hay = [text.label, text.desc, text.extra, label(section.labelKey), label(page.labelKey)].join(' ').toLowerCase();
                return words.every(w => hay.includes(w));
            });
    }

    _searchRank(text) {
        const words = this._searchWords();
        const name = ` ${text.label.toLowerCase().replace(/[^\p{L}\p{N}]+/gu, ' ')}`;
        if (words.every(w => name.includes(` ${w}`))) return 0;
        return words.every(w => name.includes(w)) ? 1 : 2;
    }

    _mark(value) {
        const words = this._searchWords();
        if (!words.length) return escapeHtml(value);
        const re = new RegExp(`(${words.map(w => w.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('|')})`, 'ig');
        return String(value).split(re).map((part, i) => i % 2 ? `<mark>${escapeHtml(part)}</mark>` : escapeHtml(part)).join('');
    }

    _controlHtml(item, ms) {
        const name = escapeAttr(label(item.labelKey));
        const select = (options, value) =>
            `<select class="st-select" id="${item.id}" data-key="${item.key}" aria-label="${name}">${optionsHtml(options, value)}</select>`;
        switch (item.type) {
            case 'toggle':
                return `<label class="switch"><input type="checkbox" id="${item.id}" data-key="${item.key}" aria-label="${name}" ${this._value(item.key, ms) ? 'checked' : ''}><span class="slider"></span></label>`;
            case 'select':
                return select(item.options(), this._value(item.key, ms));
            case 'number':
                return `<input type="number" class="st-num" id="${item.id}" data-key="${item.key}" aria-label="${name}" min="${CONFIG_EDITOR_FONT_MIN}" max="${CONFIG_EDITOR_FONT_MAX}" step="1" value="${this._value(item.key, ms)}">`;
            case 'path': {
                const file = item.picker === 'file';
                return `
                    <div class="st-path">
                        <input type="text" id="${item.id}" data-key="${item.key}" aria-label="${name}" value="${escapeAttr(this._value(item.key, ms))}" placeholder="${file ? escapeAttr(window._t('settings_auto_detected')) : ''}" spellcheck="false" autocomplete="off">
                        <button type="button" class="st-btn" data-browse="${item.target}" data-picker="${item.picker}">${icon(file ? 'file-search' : 'folder-open')}${escapeHtml(window._t('settings_browse'))}</button>
                    </div>`;
            }
            case 'keybind':
                return `<button type="button" class="st-key" data-keybind-id="${item.bind}" title="${escapeAttr(window._t('keybind_click_to_change'))}">${escapeHtml((this._keybindDraft || getKeybinds(ms))[item.bind])}</button>`;
            case 'action':
                return `<button type="button" class="st-btn${item.danger ? ' danger' : ''}" data-action="${item.name}">${icon(item.icon)}${escapeHtml(window._t(item.buttonKey || item.labelKey))}</button>`;
            case 'theme':
                return `${select(this._themeOptions(ms), this._themeState(ms).id)}
                    <div class="st-strip">${THEME_ACTIONS.map(([action, ico, key]) =>
                        `<button type="button" class="st-btn small" data-action="${action}" title="${escapeAttr(window._t(`${key}_hint`))}">${icon(ico)}${escapeHtml(window._t(key))}</button>`).join('')}</div>`;
            case 'nexus':
                return ms?.nexusLoggedIn
                    ? `<button type="button" class="st-btn" data-action="nexus-logout">${icon('log-out')}${escapeHtml(window._t('nexus_logout'))}</button>`
                    : `<button type="button" class="st-btn" data-action="nexus-login">${icon('log-in')}${escapeHtml(window._t('nexus_login'))}</button>`;
            default:
                return '';
        }
    }

    _rowHtml({ item, section, page }, ms) {
        if (item.type === 'backups' && !this.searchQuery) {
            return `
                <div class="st-table">
                    <div id="backups-toolbar">${this.renderBackupsToolbar()}</div>
                    <div id="backups-list" class="backups-table-wrap">${this.renderBackupsTable()}</div>
                </div>`;
        }
        if (item.type === 'nxm-apps' && !this.searchQuery) return this._nxmAppsHtml(ms);
        if (item.type === 'nxm-games' && !this.searchQuery) return this._nxmGamesHtml(ms);
        const text = this._itemText(item, ms);
        const control = TABLE_TYPES.includes(item.type)
            ? `<button type="button" class="st-btn" data-page="${page.id}" data-sub="${subOf(page, section)}" data-jump="${section.id}">${escapeHtml(window._t('open'))}${icon('arrow-right')}</button>`
            : this._controlHtml(item, ms);
        return `
            <div class="st-row">
                <div>
                    <div class="st-label">${this._mark(text.label)}</div>
                    ${text.desc ? `<div class="st-desc">${this._mark(text.desc)}</div>` : ''}
                </div>
                ${control}
            </div>`;
    }

    _nxmAppsHtml(ms) {
        const missing = new Set(ms?.nxmProxyMissing || []);
        const saved = new Map(this._hostValue('nxmProxy', ms).apps.map(a => [a.id, a.location]));
        const rows = this._value('nxmProxy', ms).apps.map(app => `
            <div class="st-nxm st-nxm-app" data-nxm-app="${escapeAttr(app.id)}">
                <input type="text" data-nxm-field="name" value="${escapeAttr(app.name)}" aria-label="${escapeAttr(window._t('nxm_app_name'))}" spellcheck="false" autocomplete="off">
                <input type="text" data-nxm-field="location" value="${escapeAttr(app.location)}" title="${escapeAttr(app.location)}" aria-label="${escapeAttr(window._t('nxm_app_location'))}" spellcheck="false" autocomplete="off">
                <button type="button" class="st-btn" data-nxm-do="browse">${icon('file-search')}${escapeHtml(window._t('settings_browse'))}</button>
                ${this._nxmRemoveHtml()}
                ${missing.has(app.id) && saved.get(app.id) === app.location ? `<div class="st-nxm-warn">${escapeHtml(window._t('nxm_app_missing'))}</div>` : ''}
            </div>`).join('');
        return `
            <div class="st-nxm-note st-desc">${escapeHtml(window._t('nxm_apps_desc'))}</div>
            ${rows ? `<div class="st-nxm st-nxm-app st-nxm-head"><span>${escapeHtml(window._t('nxm_app_name'))}</span><span>${escapeHtml(window._t('nxm_app_location'))}</span></div>${rows}` : ''}
            <div class="st-nxm-foot"><button type="button" class="st-btn" data-nxm-do="add-app">${icon('plus')}${escapeHtml(window._t('nxm_add_app'))}</button></div>`;
    }

    _nxmGamesHtml(ms) {
        const { apps, games, everythingElse } = this._value('nxmProxy', ms);
        const pick = (current) => `
            <select class="st-select" data-nxm-field="app" aria-label="${escapeAttr(window._t('nxm_app'))}">
                ${optionsHtml([...(apps.some(a => a.id === current) ? [] : [['', window._t('nxm_none')]]), ...apps.map(a => [a.id, a.name])], current)}
            </select>`;
        const rows = games.map((g, i) => `
            <div class="st-nxm st-nxm-game" data-nxm-game="${i}">
                <input type="text" data-nxm-field="game" list="nxm-game-list" value="${escapeAttr(this._nxmGameName(g))}" placeholder="${escapeAttr(window._t('nxm_game_placeholder'))}" aria-label="${escapeAttr(window._t('nxm_game'))}" spellcheck="false" autocomplete="off">
                ${pick(g.app)}
                ${this._nxmRemoveHtml()}
            </div>`).join('');
        return `
            <div class="st-nxm-note st-desc">${escapeHtml(window._t('nxm_games_desc'))}</div>
            <div class="st-nxm st-nxm-game st-nxm-head"><span>${escapeHtml(window._t('nxm_game'))}</span><span>${escapeHtml(window._t('nxm_app'))}</span></div>
            <div class="st-nxm st-nxm-game"><b>Fallout 76</b><b>F76 Manager</b></div>
            ${rows}
            <div class="st-nxm st-nxm-game" data-nxm-game="else"><b>${escapeHtml(window._t('nxm_everything_else'))}</b>${pick(everythingElse)}</div>
            <div class="st-nxm-foot"><button type="button" class="st-btn" data-nxm-do="add-game" ${apps.length ? '' : 'disabled'}>${icon('plus')}${escapeHtml(window._t('nxm_add_game'))}</button></div>`;
    }

    _nxmRemoveHtml() {
        const text = escapeAttr(window._t('nxm_remove'));
        return `<button type="button" class="st-btn danger" data-nxm-do="remove" title="${text}" aria-label="${text}">${icon('trash-2')}</button>`;
    }

    _nxmGameName(g) {
        return g.name && g.name !== g.game ? g.name : this._nexusGames?.byId.get(g.game) || g.name || g.game;
    }

    _nxmGameFrom(text) {
        const typed = text.trim().toLowerCase();
        const address = /nexusmods\.com\/(?:games\/)?([a-z0-9]+)/.exec(typed);
        const game = address ? address[1] : this._nexusGames?.byName.get(typed) || typed.replace(/[^a-z0-9]/g, '');
        return { game, name: this._nexusGames?.byId.get(game) || (address ? game : text.trim()) };
    }

    _editNxm(change, repaint = true) {
        const value = structuredClone(this._value('nxmProxy', this._managerSettings()));
        change(value);
        this._edit('nxmProxy', value);
        if (repaint) this._paint({ keepScroll: true });
    }

    _nxmClick(button) {
        const appId = button.closest('[data-nxm-app]')?.dataset.nxmApp;
        const gameIndex = Number(button.closest('[data-nxm-game]')?.dataset.nxmGame);
        switch (button.dataset.nxmDo) {
            case 'add-app':
            case 'browse': {
                this._nxmPicking = appId || '';
                const app = this._value('nxmProxy', this._managerSettings()).apps.find(a => a.id === appId);
                this.postToHost('BROWSE_EXECUTABLE', { target: 'nxmApp', path: app?.location || '' });
                break;
            }
            case 'add-game':
                this._editNxm(v => v.games.push({ game: '', name: '', app: v.everythingElse || v.apps[0].id }));
                [...document.querySelectorAll('[data-nxm-field="game"]')].pop()?.focus();
                break;
            case 'remove':
                this._editNxm(v => {
                    if (!appId) return v.games.splice(gameIndex, 1);
                    v.apps = v.apps.filter(a => a.id !== appId);
                    v.games = v.games.filter(g => g.app !== appId);
                    if (v.everythingElse === appId) v.everythingElse = '';
                });
                break;
        }
    }

    _nxmInput(el, done) {
        const field = el.dataset.nxmField;
        const appId = el.closest('[data-nxm-app]')?.dataset.nxmApp;
        const gameIndex = el.closest('[data-nxm-game]')?.dataset.nxmGame;
        this._editNxm(v => {
            if (appId) v.apps.find(a => a.id === appId)[field] = el.value;
            else if (gameIndex === 'else') v.everythingElse = el.value;
            else if (field === 'app') v.games[gameIndex].app = el.value;
            else Object.assign(v.games[gameIndex], this._nxmGameFrom(el.value));
        }, false);
        if (appId && field === 'name') {
            document.querySelectorAll('[data-nxm-game] option').forEach(o => { if (o.value === appId) o.textContent = el.value; });
        } else if (done && field === 'game' && el.value.trim()) {
            el.value = this._nxmGameName(this._nxmGameFrom(el.value));
        }
    }

    handleNxmAppPicked({ location, name }) {
        this._editNxm(v => {
            const app = v.apps.find(a => a.id === this._nxmPicking);
            if (app) {
                app.location = location;
                return;
            }
            const id = Math.random().toString(36).slice(2, 10);
            v.apps.push({ id, name, location });
            v.everythingElse ||= id;
        });
    }

    handleNexusGames({ games }) {
        this._nexusGames = {
            byId: new Map(games.map(([id, name]) => [id, name])),
            byName: new Map(games.map(([id, name]) => [name.toLowerCase(), id]))
        };
        this._mountNxm();
        const typing = document.activeElement?.matches('[data-nxm-field]');
        if (!typing && document.querySelector('.st-main [data-nxm-game]')) this._paint({ keepScroll: true });
    }

    _mountNxm() {
        if (!document.querySelector('.st-main [data-nxm-game]')) return;
        if (!this._nexusGames) {
            if (!this._nexusGamesAsked) this.postToHost('GET_NEXUS_GAMES');
            this._nexusGamesAsked = true;
        } else if (!document.getElementById('nxm-game-list')) {
            const list = document.createElement('datalist');
            list.id = 'nxm-game-list';
            list.innerHTML = [...this._nexusGames.byId.values()].map(name => `<option value="${escapeAttr(name)}"></option>`).join('');
            document.querySelector('.st-page').append(list);
        }
    }

    _titleHtml(ms) {
        if (this.searchQuery) {
            const n = this._searchHits(ms).length;
            return `<h2>${escapeHtml(n === 1
                ? window._t('settings_search_result_one', this.searchQuery)
                : window._t('settings_search_results', n, this.searchQuery))}</h2>`;
        }
        const page = pageById(this.activeTab);
        const pageLabel = escapeHtml(label(page.labelKey));
        const sub = menuOf(page).find(([id]) => id === this.activeSub);
        return sub
            ? `<button type="button" class="st-crumb" data-page="${page.id}">${pageLabel}${icon('chevron-right')}</button><h2>${escapeHtml(label(sub[1]))}</h2>`
            : `<h2>${pageLabel}</h2>`;
    }

    _menuHtml(ms) {
        const searching = !!this.searchQuery;
        const hits = this._searchHits(ms);
        const count = (n) => n ? `<span class="st-hit">${n}</span>` : '';

        return PAGES.map(page => {
            const mine = hits.filter(h => h.page === page);
            const menu = menuOf(page);
            const isOpen = searching
                ? mine.length > 0 && !this.searchClosedPages.has(page.id)
                : this.openPages.has(page.id);
            const here = !searching && this.activeTab === page.id;
            const active = here && (!this.activeSub || !isOpen);
            const pageLabel = label(page.labelKey);
            const arrowText = window._t(isOpen ? 'settings_collapse' : 'settings_expand');

            const subs = menu.map(([id, key]) => {
                const n = mine.filter(h => subOf(page, h.section) === id).length;
                const current = here && this.activeSub === id;
                return `<button type="button" class="st-sub${current ? ' is-active' : ''}${searching && !n ? ' st-none' : ''}" data-page="${page.id}" data-sub="${id}" ${current ? 'aria-current="page"' : ''}><span>${escapeHtml(label(key))}</span>${count(n)}</button>`;
            }).join('');

            return `
                <div class="${searching && !mine.length ? 'st-none' : ''}">
                    <div class="st-catrow${active ? ' is-active' : ''}${here ? ' in-path' : ''}">
                        <button type="button" class="st-cat" data-page="${page.id}" ${active ? 'aria-current="page"' : ''}>${icon(page.icon)}<span>${escapeHtml(pageLabel)}</span>${isOpen && menu.length ? '' : count(mine.length)}</button>
                        ${menu.length ? `<button type="button" class="st-tog" data-toggle-page="${page.id}" aria-expanded="${isOpen}" title="${escapeAttr(arrowText)}" aria-label="${escapeAttr(`${arrowText}: ${pageLabel}`)}">${icon('chevron-right')}</button>` : ''}
                    </div>
                    ${menu.length ? `<div class="st-subs${isOpen ? ' open' : ''}"><div>${subs}</div></div>` : ''}
                </div>`;
        }).join('');
    }

    _pageHtml(ms) {
        const page = pageById(this.activeTab);
        const sections = page.sections.filter(s =>
            (!this.activeSub || subOf(page, s) === this.activeSub) && (!s.needs || this._value(s.needs, ms)));
        const html = sections.map(section => `
            <section class="st-group" data-section="${section.id}">
                ${sections.length > 1 ? `<div class="st-group-head"><h3>${escapeHtml(label(section.labelKey))}</h3></div>` : ''}
                <div class="st-card">${section.items.map(item => this._rowHtml({ item, section, page }, ms)).join('')}</div>
            </section>`).join('');
        return page.id !== 'keybinds' ? html : `${html}
            <div class="st-group">
                <button type="button" class="st-btn" id="btn-reset-keybinds">${icon('rotate-ccw')}${escapeHtml(window._t('keybind_reset_defaults'))}</button>
            </div>`;
    }

    _searchHtml(ms) {
        const hits = this._searchHits(ms);
        if (!hits.length) {
            return `
                <div class="st-empty">
                    ${icon('search-x')}
                    <div><b>${escapeHtml(window._t('settings_search_empty', this.searchQuery))}</b>${escapeHtml(window._t('settings_search_empty_hint'))}</div>
                    <button type="button" class="st-btn" data-clear-search>${escapeHtml(window._t('settings_search_clear'))}</button>
                </div>`;
        }
        const ranked = hits.map(h => ({ section: h.section, rank: this._searchRank(h.text) })).sort((a, b) => a.rank - b.rank);
        return [...new Set(ranked.map(h => h.section))].map(section => {
            const mine = hits.filter(h => h.section === section);
            const page = mine[0].page;
            const pageLabel = label(page.labelKey);
            const sectionLabel = label(section.labelKey);
            const head = page === TOP_BAR
                ? `<h3>${escapeHtml(sectionLabel)}</h3>`
                : `<button type="button" class="st-go" data-page="${page.id}" data-sub="${subOf(page, section)}" data-jump="${section.id}" title="${escapeAttr(window._t('open'))}">${pageLabel === sectionLabel ? '' : escapeHtml(pageLabel) + icon('chevron-right')}<b>${escapeHtml(sectionLabel)}</b></button>`;
            return `
                <section class="st-group">
                    <div class="st-group-head">${head}</div>
                    <div class="st-card">${mine.map(h => this._rowHtml(h, ms)).join('')}</div>
                </section>`;
        }).join('');
    }

    _contentHtml(ms) {
        return this.searchQuery ? this._searchHtml(ms) : this._pageHtml(ms);
    }

    _saveButtonHtml(ms) {
        const n = this._unsavedCount(ms);
        return `${icon('save')}<span>${escapeHtml(window._t('save_changes'))}</span>${n ? `<span class="st-unsaved" title="${escapeAttr(window._t('settings_unsaved_count', n))}">${n}</span>` : ''}`;
    }

    render(data) {
        const ms = data?.managerSettings || {};
        const t = (k) => escapeHtml(window._t(k));
        const hasNexus = !!ms.nexusLoggedIn;
        const searchText = escapeAttr(window._t('settings_search_placeholder'));
        const clearText = escapeAttr(window._t('settings_search_clear'));

        return `
            <div class="settings-page st-page animate-fade">
                <div class="settings-header-bar">
                    <div class="settings-header-left">
                        <div class="settings-lang-wrap">
                            <label for="language-select">${t('ui_language_label')}</label>
                            <select class="settings-select" id="language-select" data-key="language">${optionsHtml(LANGUAGES, this._value('language', ms))}</select>
                        </div>
                        <div class="settings-lang-wrap settings-theme-picker">
                            <label for="ui-theme-select">${t('ui_theme_label')}</label>
                            <select class="settings-select" id="ui-theme-select" data-key="uiTheme">${optionsHtml(this._themeOptions(ms), this._themeState(ms).id)}</select>
                        </div>
                    </div>
                    <div class="settings-header-actions">
                        <div class="settings-nexus-wrap" title="${escapeAttr(window._t(hasNexus ? 'nexus_connected_desc' : 'nexus_login_sso_hint'))}">
                            ${Settings.nexusControlsHtml(hasNexus)}
                        </div>
                        <button type="button" class="btn primary" id="save-settings">${this._saveButtonHtml(ms)}</button>
                        <div class="mods-actions-menu-wrap settings-theme-actions-wrap">
                            <button type="button" class="btn-secondary mods-actions-trigger" id="btn-settings-theme-actions" aria-haspopup="true" aria-expanded="false" title="${escapeAttr(window._t('actions'))}">
                                <i data-lucide="more-horizontal"></i>
                            </button>
                            <div class="mods-actions-dropdown" id="settings-theme-actions-dropdown" hidden>
                                ${THEME_ACTIONS.map(([action, ico, key]) => `
                                <button type="button" class="mods-actions-item" data-action="${action}" title="${escapeAttr(window._t(`${key}_hint`))}">
                                    ${icon(ico)}
                                    <span>${t(key)}</span>
                                </button>`).join('')}
                                <button type="button" class="mods-actions-item" id="btn-edit-theme" title="${escapeAttr(window._t('theme_edit_hint'))}" hidden>
                                    <i data-lucide="pencil"></i>
                                    <span>${t('theme_edit')}</span>
                                </button>
                                <button type="button" class="mods-actions-item danger" id="btn-delete-theme" title="${escapeAttr(window._t('theme_delete_hint'))}" hidden>
                                    <i data-lucide="trash-2"></i>
                                    <span>${t('theme_delete')}</span>
                                </button>
                            </div>
                        </div>
                    </div>
                </div>

                <header class="st-head">
                    <div class="st-title">${this._titleHtml(ms)}</div>
                    <div class="st-search">
                        <i data-lucide="search"></i>
                        <input type="search" id="settings-search" placeholder="${searchText}" aria-label="${searchText}" value="${escapeAttr(this.searchQuery)}" autocomplete="off" spellcheck="false">
                        <button type="button" data-clear-search title="${clearText}" aria-label="${clearText}" ${this.searchQuery ? '' : 'hidden'}><i data-lucide="x"></i></button>
                    </div>
                </header>

                <div class="st-body">
                    <nav class="st-nav" aria-label="${escapeAttr(window._t('settings_menu_label'))}"><div class="st-tree">${this._menuHtml(ms)}</div></nav>
                    <div class="st-main">${this._contentHtml(ms)}</div>
                </div>
            </div>
        `;
    }

    static nexusControlsHtml(hasNexus) {
        const t = (k) => window._t(k);
        return hasNexus
            ? `<div class="nexus-connected">
                    <span>
                        <i data-lucide="check-circle"></i>
                        ${t('nexus_connection')}
                    </span>
                    <button type="button" class="btn secondary nexus-logout-icon" data-action="nexus-logout" title="${escapeAttr(t('nexus_logout'))}" aria-label="${escapeAttr(t('nexus_logout'))}">
                        <i data-lucide="log-out"></i>
                    </button>
                </div>`
            : `<button type="button" class="btn primary nexus-login-btn" data-action="nexus-login">
                    <i data-lucide="log-in"></i>
                    <span>${t('nexus_login')}</span>
                </button>`;
    }

    _updateSaveButton() {
        const button = document.getElementById('save-settings');
        if (!button) return;
        button.innerHTML = this._saveButtonHtml(this._managerSettings());
        window.lucide?.createIcons();
    }

    _paint({ keepScroll = false } = {}) {
        const main = document.querySelector('.st-page .st-main');
        if (!main) return;
        const ms = this._managerSettings();
        const top = main.scrollTop;
        document.querySelector('.st-title').innerHTML = this._titleHtml(ms);
        document.querySelector('.st-tree').innerHTML = this._menuHtml(ms);
        main.innerHTML = this._contentHtml(ms);
        main.scrollTop = keepScroll ? top : 0;
        document.querySelector('.st-search [data-clear-search]').hidden = !this.searchQuery;
        this._mountContent(!keepScroll);
        this._updateSaveButton();
    }

    _mountContent(isNewView) {
        this.mountKeybindEditors();
        this.mountBackupHandlers();
        this._mountNxm();
        this._nxmPainted = this._value('nxmProxy', this._managerSettings());
        const usesBackups = document.querySelector('.st-main :is(#backups-list, [data-action="delete-all-backups"])');
        if (usesBackups && (!this._backupsLoaded || (isNewView && !this.searchQuery))) this.requestBackupsList();
    }

    setSearch(query) {
        this.searchQuery = query.trim();
        this.searchClosedPages.clear();
        const input = document.getElementById('settings-search');
        if (input && input.value.trim() !== this.searchQuery) input.value = this.searchQuery;
        this._paint();
    }

    openPage(tab, sub = '', jumpTo = '') {
        this.openFindView(sub ? `${tab}/${sub}` : tab);
        this._newBackups.clear();
        this._backupBaseline = null;
        const input = document.getElementById('settings-search');
        if (input) input.value = '';
        this._paint();

        const main = document.querySelector('.st-main');
        const target = jumpTo && main?.querySelector(`[data-section="${jumpTo}"]`);
        if (target && target !== main.firstElementChild) {
            main.scrollTop = target.getBoundingClientRect().top - main.getBoundingClientRect().top;
        }
    }

    get findView() {
        const view = this.activeSub ? `${this.activeTab}/${this.activeSub}` : this.activeTab;
        return this.searchQuery ? `${view}?${this.searchQuery}` : view;
    }

    set findView(value) {
        const [, view, query = ''] = /^([^?]*)(?:\?(.*))?$/s.exec(value);
        [this.activeTab, this.activeSub = ''] = view.split('/');
        this.searchQuery = query;
    }

    findViewTabs() {
        return PAGES.flatMap(page => page.id === this.activeTab && this.activeSub && !this.searchQuery
            ? menuOf(page).map(([id, labelKey]) => ({ value: `${page.id}/${id}`, labelKey }))
            : [{ value: page.id, labelKey: page.labelKey }]);
    }

    openFindView(value) {
        this.findView = value;
        this.openPages.add(this.activeTab);
        if (this.activeTab !== 'advanced') this.closeBackupPreviewModal(true);
    }

    updateValues(data) {
        if (window.app?.currentSection !== 'settings' || !data) return;
        const ms = data.managerSettings || {};
        const platformChanged = this._syncDraft(data);
        this._applyLiveOverrides();

        document.querySelectorAll('.st-page [data-key]').forEach(el => {
            const typing = el === document.activeElement && el.matches('input[type="text"], input[type="number"]');
            if (!typing || platformChanged) this._setControl(el, ms);
        });

        if (document.querySelector('.st-main [data-nxm-do]') && !(('nxmProxy' in this._draft) || same(this._nxmPainted, this._value('nxmProxy', ms)))) {
            this._paint({ keepScroll: true });
        }

        const hasNexus = !!ms.nexusLoggedIn;
        const wrap = document.querySelector('.settings-nexus-wrap');
        if (wrap && !wrap.querySelector(`[data-action="${hasNexus ? 'nexus-logout' : 'nexus-login'}"]`)) {
            wrap.innerHTML = Settings.nexusControlsHtml(hasNexus);
            wrap.title = window._t(hasNexus ? 'nexus_connected_desc' : 'nexus_login_sso_hint');
            if (this.searchQuery) this._paint({ keepScroll: true });
        }
        this._updateSaveButton();
    }

    _setControl(el, ms) {
        const key = el.dataset.key;
        const value = key === 'uiTheme' ? this._themeState(ms).id : this._value(key, ms);
        if (el.type === 'checkbox') el.checked = !!value;
        else if (el.value !== String(value)) el.value = String(value);
    }

    onMount(data) {
        this._syncDraft(data);
        this._applyLiveOverrides();

        const root = document.querySelector('.st-page');
        if (!root) return;

        root.addEventListener('click', (e) => {
            const button = e.target.closest('button');
            if (!button) return;
            const { page, sub, jump, togglePage, browse, picker, action } = button.dataset;

            if (button.dataset.nxmDo) {
                this._nxmClick(button);
            } else if (togglePage) {
                const set = this.searchQuery ? this.searchClosedPages : this.openPages;
                if (!set.delete(togglePage)) set.add(togglePage);
                this._paint({ keepScroll: true });
                document.querySelector(`.st-tog[data-toggle-page="${togglePage}"]`)?.focus();
            } else if (page) {
                const fromMenu = !!button.closest('.st-nav');
                this.openPage(page, sub, jump);
                if (fromMenu) document.querySelector(`.st-nav [data-page="${page}"]${sub ? `[data-sub="${sub}"]` : ''}`)?.focus();
            } else if ('clearSearch' in button.dataset) {
                this.setSearch('');
                document.getElementById('settings-search')?.focus();
            } else if (browse) {
                window.chrome.webview.postMessage({
                    type: picker === 'file' ? 'BROWSE_EXECUTABLE' : 'BROWSE_FOLDER',
                    target: browse,
                    path: this.getCurrentPathForTarget(browse)
                });
            } else if (action) {
                this.runAction(action);
            } else if (button.id === 'save-settings') {
                this.saveSettings();
            }
        });

        root.addEventListener('input', (e) => {
            const el = e.target;
            const key = el.dataset.key;
            if (el.id === 'settings-search') this.setSearch(el.value);
            else if (el.dataset.nxmField) this._nxmInput(el, false);
            else if (key && el.type === 'text') this._edit(key, el.value);
            else if (key && el.type === 'number' && el.value !== '') this._edit(key, clampConfigEditorFontSize(el.value));
        });

        root.addEventListener('change', (e) => {
            const el = e.target;
            const key = el.dataset.key;
            if (el.dataset.nxmField) this._nxmInput(el, true);
            if (!key) return;
            if (el.type === 'checkbox') this._edit(key, el.checked);
            else if (key === 'configEditorFontFamily') this._edit(key, normalizeConfigEditorFontFamily(el.value));
            else if (el.matches('select')) this._edit(key, el.value);
            const ms = this._managerSettings();
            root.querySelectorAll(`[data-key="${key}"]`).forEach(other => this._setControl(other, ms));
            if (key === 'nxmProxyEnabled' && !this.searchQuery) this._paint({ keepScroll: true });
        });

        document.getElementById('settings-search')?.addEventListener('keydown', (e) => {
            if (e.key !== 'Escape' || !e.target.value) return;
            e.preventDefault();
            e.stopPropagation();
            this.setSearch('');
        });

        this._mountSettingsThemeActionsMenu();
        this._mountContent(true);
    }

    mountKeybindEditors() {
        if (this._keybindCaptureAbort) {
            this._keybindCaptureAbort.abort();
            this._keybindCaptureAbort = null;
        }
        window.__keybindCapturing = false;

        const panel = document.querySelector('.st-main');
        const buttons = [...(panel?.querySelectorAll('[data-keybind-id]') || [])];
        if (!buttons.length) return;

        if (!this._keybindDraft) this._keybindDraft = getKeybinds(this._managerSettings());

        this._keybindCaptureAbort = new AbortController();
        const { signal } = this._keybindCaptureAbort;

        const stopCapture = () => {
            window.__keybindCapturing = false;
            buttons.forEach(btn => {
                btn.classList.remove('listening');
                btn.textContent = this._keybindDraft[btn.dataset.keybindId] || '';
            });
        };

        buttons.forEach(btn => {
            btn.addEventListener('click', () => {
                stopCapture();
                window.__keybindCapturing = true;
                btn.classList.add('listening');
                btn.textContent = window._t('keybind_press_keys');
            }, { signal });
        });

        document.addEventListener('keydown', (e) => {
            if (!window.__keybindCapturing) return;
            e.preventDefault();
            e.stopPropagation();

            if (e.key === 'Escape') {
                stopCapture();
                return;
            }

            const chord = formatChordFromEvent(e);
            const id = buttons.find(btn => btn.classList.contains('listening'))?.dataset.keybindId;
            if (!chord || !id) return;

            const conflict = findKeybindConflict(this._keybindDraft, id, chord);
            if (conflict) {
                window.app?.showBanner?.({
                    type: 'warning',
                    text: window._t('keybind_conflict', chord, window._t(KEYBIND_DEFINITIONS.find(d => d.id === conflict)?.labelKey || conflict))
                });
                return;
            }

            this._keybindDraft = { ...this._keybindDraft, [id]: chord };
            saveKeybindsLocal(this._keybindDraft);
            stopCapture();
            this._updateSaveButton();
        }, { signal, capture: true });

        document.getElementById('btn-reset-keybinds')?.addEventListener('click', () => {
            this._keybindDraft = { ...DEFAULT_KEYBINDS };
            saveKeybindsLocal(this._keybindDraft);
            this._paint({ keepScroll: true });
        }, { signal });
    }

    getCurrentPathForTarget(target) {
        const item = PATH_ITEMS.find(p => p.target === target);
        return item ? String(this._value(item.key, this._managerSettings())) : '';
    }

    postToHost(type, extra = {}) {
        if (!window.chrome?.webview?.postMessage) {
            window.app?.showBanner?.({ type: 'error', text: window._t('action_unavailable') });
            return false;
        }
        window.chrome.webview.postMessage({ type, ...extra });
        return true;
    }

    handleTransferMods(direction) {
        return window.transferModsAcrossPlatforms?.(direction);
    }

    isNewBackup(backup) {
        return Date.now() - (this._newBackups.get(backup.id) ?? -Infinity) < NEW_BACKUP_MS;
    }

    getFilteredBackups() {
        const all = this.backups || [];
        let list = [...all.filter(b => this.isNewBackup(b)), ...all.filter(b => !this.isNewBackup(b))];
        if (this.backupListFilter) {
            list = list.filter(b => b.type === this.backupListFilter);
        }
        const q = (this.backupSearchQuery || '').trim().toLowerCase();
        if (q) {
            list = list.filter(b => {
                const hay = `${b.label || ''} ${b.type || ''} ${b.created || ''}`.toLowerCase();
                return hay.includes(q);
            });
        }
        return list;
    }

    backupTypeLabel(type) {
        const key = `backup_type_${type}`;
        const translated = window._t(key);
        return translated !== key ? translated : type;
    }

    formatBackupDate(created) {
        if (!created) return '—';
        const d = new Date(created);
        if (Number.isNaN(d.getTime())) return created.replace('Z', '').slice(0, 19);
        return d.toLocaleString(undefined, { dateStyle: 'short', timeStyle: 'short' });
    }

    formatBackupLabel(b) {
        const label = b.label || '';
        if (b.type === 'mods') {
            return label.replace(/^ModsBackup_/i, '').replace(/\.zip$/i, '');
        }
        if (label.includes('/')) return label.split('/').pop();
        return label;
    }

    renderBackupsToolbar() {
        const total = (this.backups || []).length;
        const shown = this.getFilteredBackups().length;
        const countText = total === 0
            ? ''
            : window._t('backups_showing_count', shown, total);
        const filters = [
            { id: null, key: 'backups_filter_all' },
            { id: 'mods', key: 'backup_type_mods' },
            { id: 'configs', key: 'backup_type_configs' },
            { id: 'ini', key: 'backup_type_ini' }
        ];
        const chips = filters.map(f => {
            const active = this.backupListFilter === f.id;
            return `<button type="button" class="backups-filter-chip${active ? ' is-active' : ''}" data-filter="${f.id ?? ''}">${window._t(f.key)}</button>`;
        }).join('');
        return `
            <div class="backups-toolbar">
                <input type="search" id="backups-search" class="backups-search" placeholder="${escapeAttr(window._t('backups_search_placeholder'))}" value="${escapeAttr(this.backupSearchQuery)}" autocomplete="off" />
                <div class="backups-filter-chips" role="group" aria-label="${escapeAttr(window._t('backups_filter_label'))}">${chips}</div>
                <span class="backups-count text-muted">${escapeHtml(countText)}</span>
            </div>
        `;
    }

    renderBackupsTable() {
        const filtered = this.getFilteredBackups();
        if (!this.backups || this.backups.length === 0) {
            return `<div class="backups-empty text-muted">${window._t('backups_empty')}</div>`;
        }
        if (filtered.length === 0) {
            const emptyKey = this.backupListFilter === 'mods' ? 'no_mods_backups_found' : 'backups_no_matches';
            return `<div class="backups-empty text-muted">${window._t(emptyKey)}</div>`;
        }
        const rows = filtered.map(b => {
            const selected = this.backupPreviewId === b.id;
            const isNew = this.isNewBackup(b);
            const date = escapeHtml(this.formatBackupDate(b.created));
            return `
                <tr class="backup-row${selected ? ' is-selected' : ''}${isNew ? ' st-new' : ''}" data-backup-id="${escapeAttr(b.id)}" data-backup-type="${escapeAttr(b.type)}">
                    <td><span class="backup-type-badge">${escapeHtml(this.backupTypeLabel(b.type))}</span></td>
                    <td class="backup-name-cell" title="${escapeAttr(b.label)}">${escapeHtml(this.formatBackupLabel(b))}</td>
                    <td class="text-muted" title="${date}">${isNew ? `<span class="st-hit">${escapeHtml(window._t('settings_just_now'))}</span>` : date}</td>
                    <td class="text-muted">${b.fileCount}</td>
                    <td class="backup-actions-cell">
                        <button type="button" class="st-btn small btn-preview-backup" data-id="${escapeAttr(b.id)}" title="${escapeAttr(window._t('preview'))}" aria-label="${escapeAttr(window._t('preview'))}"><i data-lucide="eye"></i></button>
                        <button type="button" class="st-btn small btn-restore-backup" data-id="${escapeAttr(b.id)}" data-backup-type="${escapeAttr(b.type)}"><i data-lucide="rotate-ccw"></i>${escapeHtml(window._t('restore'))}</button>
                        <button type="button" class="st-btn small danger btn-delete-backup" data-id="${escapeAttr(b.id)}" title="${escapeAttr(window._t('delete'))}" aria-label="${escapeAttr(window._t('delete'))}"><i data-lucide="trash-2"></i></button>
                    </td>
                </tr>
            `;
        }).join('');
        return `
            <table class="backups-table">
                <thead>
                    <tr>
                        <th>${window._t('backup_col_type')}</th>
                        <th>${window._t('backup_col_name')}</th>
                        <th>${window._t('backup_col_date')}</th>
                        <th>${window._t('backup_col_files')}</th>
                        <th></th>
                    </tr>
                </thead>
                <tbody>${rows}</tbody>
            </table>
        `;
    }

    renderBackupPreviewModalBody() {
        if (!this.backupPreviewId) return '';
        const backup = (this.backups || []).find(b => b.id === this.backupPreviewId);
        const title = backup ? this.formatBackupLabel(backup) : this.backupPreviewId;
        const typeLabel = backup ? this.backupTypeLabel(backup.type) : '';
        if (this.backupPreviewLoading) {
            return `<p class="text-muted backup-preview-modal-loading">${window._t('backup_detail_loading')}</p>`;
        }
        const files = Array.isArray(this.backupPreview) ? this.backupPreview : [];
        return `
            <p class="text-muted backup-preview-modal-meta">${escapeHtml(typeLabel)} · ${files.length} ${window._t('backup_col_files').toLowerCase()}</p>
            <div class="backup-preview-files backup-preview-modal-files">
                ${files.length === 0
                    ? `<span class="text-muted">${window._t('backup_detail_no_files')}</span>`
                    : files.map(f => `<div>${escapeHtml(f)}</div>`).join('')}
            </div>
        `;
    }

    renderBackupPreviewModalShell() {
        const backup = (this.backups || []).find(b => b.id === this.backupPreviewId);
        const title = backup ? this.formatBackupLabel(backup) : (this.backupPreviewId || window._t('backup_preview_title'));
        return `
            <div class="custom-modal polished backup-preview-modal" role="dialog" aria-labelledby="backup-preview-modal-title">
                <div class="modal-header backup-preview-modal-header">
                    <div>
                        <h3 id="backup-preview-modal-title">${escapeHtml(title)}</h3>
                        <p class="text-muted backup-preview-modal-sub">${window._t('backup_preview_title')}</p>
                    </div>
                    <button type="button" class="close-status backup-preview-modal-close" aria-label="${escapeAttr(window._t('backup_detail_close'))}">&times;</button>
                </div>
                <div class="modal-body backup-preview-modal-body" id="backup-preview-modal-body">
                    ${this.renderBackupPreviewModalBody()}
                </div>
            </div>
        `;
    }

    openBackupPreviewModal() {
        this.closeBackupPreviewModal(false);
        const overlay = document.createElement('div');
        overlay.id = 'backup-preview-overlay';
        overlay.className = 'modal-overlay active backup-preview-overlay';
        overlay.innerHTML = this.renderBackupPreviewModalShell();
        document.body.appendChild(overlay);
        this._mountBackupPreviewModalHandlers(overlay);
        if (window.lucide) {
            try {
                window.lucide.createIcons({ nodes: [overlay] });
            } catch {
                window.lucide.createIcons();
            }
        }
    }

    refreshBackupPreviewModal() {
        const body = document.getElementById('backup-preview-modal-body');
        const overlay = document.getElementById('backup-preview-overlay');
        if (!overlay || !this.backupPreviewId) return;
        if (body) body.innerHTML = this.renderBackupPreviewModalBody();
        const titleEl = document.getElementById('backup-preview-modal-title');
        const backup = (this.backups || []).find(b => b.id === this.backupPreviewId);
        if (titleEl && backup) titleEl.textContent = this.formatBackupLabel(backup);
        if (window.lucide && body) {
            try {
                window.lucide.createIcons({ nodes: [overlay] });
            } catch {
                window.lucide.createIcons();
            }
        }
    }

    closeBackupPreviewModal(clearState = true) {
        document.getElementById('backup-preview-overlay')?.remove();
        if (clearState) {
            this.backupPreviewId = null;
            this.backupPreview = null;
            this.backupPreviewLoading = false;
            document.querySelectorAll('.backup-row.is-selected').forEach(r => r.classList.remove('is-selected'));
        }
    }

    _mountBackupPreviewModalHandlers(overlay) {
        const close = () => this.closeBackupPreviewModal(true);
        overlay.querySelector('.backup-preview-modal-close')?.addEventListener('click', close);
        overlay.addEventListener('click', (e) => {
            if (e.target === overlay) close();
        });
        if (!this._backupPreviewEscapeBound) {
            this._backupPreviewEscapeBound = true;
            document.addEventListener('keydown', (e) => {
                if (e.key === 'Escape' && document.getElementById('backup-preview-overlay')) {
                    this.closeBackupPreviewModal(true);
                }
            });
        }
    }

    _closeSettingsThemeActionsMenu() {
        const dropdown = document.getElementById('settings-theme-actions-dropdown');
        const trigger = document.getElementById('btn-settings-theme-actions');
        if (dropdown) dropdown.hidden = true;
        if (trigger) trigger.setAttribute('aria-expanded', 'false');
    }

    _mountSettingsThemeActionsMenu() {
        const trigger = document.getElementById('btn-settings-theme-actions');
        const dropdown = document.getElementById('settings-theme-actions-dropdown');
        if (!trigger || !dropdown) return;

        if (this._settingsThemeActionsMenuAbort) {
            this._settingsThemeActionsMenuAbort.abort();
        }
        this._settingsThemeActionsMenuAbort = new AbortController();
        const { signal } = this._settingsThemeActionsMenuAbort;

        dropdown.hidden = true;
        trigger.setAttribute('aria-expanded', 'false');

        const selectedThemeId = () => document.getElementById('ui-theme-select')?.value || '';

        trigger.addEventListener('click', (e) => {
            e.stopPropagation();
            const open = dropdown.hidden;
            const isUser = isUserThemeId(selectedThemeId());
            const deleteBtn = document.getElementById('btn-delete-theme');
            const editBtn = document.getElementById('btn-edit-theme');
            if (deleteBtn) deleteBtn.hidden = !isUser;
            if (editBtn) editBtn.hidden = !isUser;
            dropdown.hidden = !open;
            trigger.setAttribute('aria-expanded', open ? 'true' : 'false');
            if (open && window.lucide) window.lucide.createIcons();
        }, { signal });

        document.addEventListener('click', (e) => {
            if (!document.getElementById('btn-settings-theme-actions')) return;
            if (!e.target.closest('.settings-theme-actions-wrap')) {
                this._closeSettingsThemeActionsMenu();
            }
        }, { signal });

        document.getElementById('btn-edit-theme')?.addEventListener('click', (e) => {
            e.stopPropagation();
            this._closeSettingsThemeActionsMenu();
            const id = selectedThemeId();
            if (!isUserThemeId(id)) return;
            window.chrome?.webview?.postMessage({ type: 'OPEN_THEME_CREATOR', editThemeId: id });
        }, { signal });

        document.getElementById('btn-delete-theme')?.addEventListener('click', async (e) => {
            e.stopPropagation();
            this._closeSettingsThemeActionsMenu();
            const id = selectedThemeId();
            if (!isUserThemeId(id)) return;
            const theme = getRegisteredUserThemes().find((th) => th.id === id);
            const name = theme?.displayName || id;
            const ok = await window.appConfirm?.({
                title: window._t('theme_delete'),
                message: window._t('theme_delete_confirm', name),
                okText: window._t('theme_delete_ok'),
                cancelText: window._t('cancel'),
                danger: true,
            });
            if (!ok) return;
            window.chrome?.webview?.postMessage({ type: 'DELETE_USER_THEME', id });
        }, { signal });
    }

    runAction(action) {
        this._closeSettingsThemeActionsMenu();
        switch (action) {
            case 'backup-all':
                this.startBackup('BACKUP_ALL');
                break;
            case 'backup-ini':
                this.startBackup('BACKUP_INI');
                break;
            case 'backup-mods':
                this.startBackup('BACKUP_MODS');
                break;
            case 'backup-configs':
                this.startBackup('BACKUP_CONFIGS');
                break;
            case 'delete-all-backups':
                void this.handleDeleteAllBackupsClick();
                break;
            case 'clear-cache':
                this.postToHost('CLEAR_CACHE');
                break;
            case 'transfer-to-other':
                void this.handleTransferMods('to-other');
                break;
            case 'transfer-from-other':
                void this.handleTransferMods('from-other');
                break;
            case 'reset-config':
                void this.handleResetConfigClick();
                break;
            case 'theme-creator':
                this.postToHost('OPEN_THEME_CREATOR');
                break;
            case 'theme-import':
                this.postToHost('IMPORT_USER_THEME');
                break;
            case 'theme-folder':
                this.postToHost('OPEN_THEMES_FOLDER');
                break;
            case 'theme-reload':
                this.postToHost('RELOAD_USER_THEMES');
                break;
            case 'nexus-login':
                this.postToHost('NEXUS_LOGIN');
                break;
            case 'nexus-logout':
                localStorage.removeItem('nexusBannerDismissed');
                this.postToHost('NEXUS_LOGOUT');
                break;
            default:
                break;
        }
    }

    startBackup(type) {
        if (this.searchQuery) this.openPage('advanced', 'backups');
        this.backupListFilter = null;
        this.backupSearchQuery = '';
        this._newBackups.clear();
        this._backupBaseline = this._backupsLoaded ? new Set(this.backups.map(b => b.id)) : 'next-list';
        if (!this._backupsLoaded) this.requestBackupsList();
        this.updateBackupsListUI();
        this.postToHost(type);
    }

    async handleResetConfigClick() {
        const ok = await window.appConfirm({
            title: window._t('reset_config'),
            message: window._t('reset_config_confirm'),
            okText: window._t('reset_config'),
            cancelText: window._t('cancel'),
            danger: true
        });
        if (ok) this.postToHost('RESET_CONFIG');
    }

    updateBackupsListUI() {
        const toolbar = document.getElementById('backups-toolbar');
        const list = document.getElementById('backups-list');
        if (toolbar) toolbar.innerHTML = this.renderBackupsToolbar();
        if (list) list.innerHTML = this.renderBackupsTable();
        if (this.backupPreviewId && document.getElementById('backup-preview-overlay')) {
            this.refreshBackupPreviewModal();
        }
        this.mountBackupHandlers();
        if (window.lucide) window.lucide.createIcons();
    }

    toggleBackupPreview(id) {
        if (!id) return;
        if (this.backupPreviewId === id && document.getElementById('backup-preview-overlay')) {
            this.closeBackupPreviewModal(true);
            return;
        }
        this.selectBackupForPreview(id);
    }

    selectBackupForPreview(id) {
        if (!id) return;
        this.backupPreviewId = id;
        this.backupPreview = null;
        this.backupPreviewLoading = true;
        this.openBackupPreviewModal();
        const list = document.getElementById('backups-list');
        list?.querySelectorAll('.backup-row.is-selected').forEach(r => r.classList.remove('is-selected'));
        list?.querySelector(`[data-backup-id="${CSS.escape(id)}"]`)?.classList.add('is-selected');
        this.postToHost('PREVIEW_BACKUP', { id });
    }

    clearBackupSelection() {
        this.closeBackupPreviewModal(true);
    }

    async handleDeleteAllBackupsClick() {
        const count = (this.backups || []).length;
        if (count === 0) {
            window.app?.showBanner?.({ type: 'warning', text: window._t('delete_all_backups_none') });
            return;
        }
        const ok = await window.appConfirm({
            title: window._t('delete_all_backups'),
            message: window._t('delete_all_backups_confirm', count),
            okText: window._t('delete_all_backups'),
            cancelText: window._t('cancel'),
            danger: true
        });
        if (!ok) return;
        this.closeBackupPreviewModal(true);
        this.postToHost('DELETE_ALL_BACKUPS');
    }

    requestBackupsList() {
        window.chrome?.webview?.postMessage({ type: 'LIST_BACKUPS' });
    }

    handleBackupsList(payload) {
        this.backups = Array.isArray(payload?.backups) ? payload.backups : [];
        this._backupsLoaded = true;
        if (this._backupBaseline === 'next-list') {
            this._backupBaseline = new Set(this.backups.map(b => b.id));
        } else if (this._backupBaseline) {
            const isNew = (b) => !this._backupBaseline.has(b.id) && !this._newBackups.has(b.id);
            this.backups.filter(isNew).forEach(b => this._newBackups.set(b.id, Date.now()));
        }
        this.updateBackupsListUI();
    }

    handleBackupPreview(payload) {
        if (payload?.error) {
            this.backupPreviewLoading = false;
            window.app?.showBanner?.({ type: 'error', text: payload.error });
            this.refreshBackupPreviewModal();
            return;
        }
        this.backupPreviewId = payload.id;
        this.backupPreview = payload.files || [];
        this.backupPreviewLoading = false;
        if (!document.getElementById('backup-preview-overlay')) {
            this.openBackupPreviewModal();
            const list = document.getElementById('backups-list');
            list?.querySelectorAll('.backup-row.is-selected').forEach(r => r.classList.remove('is-selected'));
            list?.querySelector(`[data-backup-id="${CSS.escape(payload.id)}"]`)?.classList.add('is-selected');
        } else {
            this.refreshBackupPreviewModal();
        }
    }

    mountBackupHandlers() {
        const search = document.getElementById('backups-search');
        if (search && !search.dataset.bound) {
            search.dataset.bound = '1';
            search.addEventListener('input', () => {
                this.backupSearchQuery = search.value;
                const list = document.getElementById('backups-list');
                const toolbar = document.getElementById('backups-toolbar');
                if (list) list.innerHTML = this.renderBackupsTable();
                if (toolbar) {
                    const countEl = toolbar.querySelector('.backups-count');
                    if (countEl) {
                        const total = (this.backups || []).length;
                        const shown = this.getFilteredBackups().length;
                        countEl.textContent = total === 0 ? '' : window._t('backups_showing_count', shown, total);
                    }
                }
                this.mountBackupHandlers();
                if (window.lucide) window.lucide.createIcons();
            });
        }

        document.querySelectorAll('.backups-filter-chip').forEach(chip => {
            chip.onclick = () => {
                const raw = chip.getAttribute('data-filter');
                this.backupListFilter = raw ? raw : null;
                this.updateBackupsListUI();
            };
        });

        const listWrap = document.getElementById('backups-list');
        if (listWrap && !listWrap.dataset.rowClickBound) {
            listWrap.dataset.rowClickBound = '1';
            listWrap.addEventListener('click', (e) => {
                if (e.target.closest('button')) return;
                const row = e.target.closest('tr.backup-row');
                if (!row) return;
                const id = row.getAttribute('data-backup-id');
                if (id) this.toggleBackupPreview(id);
            });
        }

        document.querySelectorAll('.btn-preview-backup').forEach(btn => {
            btn.onclick = (e) => {
                e.stopPropagation();
                const id = btn.getAttribute('data-id');
                if (id) this.toggleBackupPreview(id);
            };
        });
        document.querySelectorAll('.btn-delete-backup').forEach(btn => {
            btn.onclick = async (e) => {
                e.stopPropagation();
                const id = btn.getAttribute('data-id');
                if (!id) return;
                const ok = await window.appConfirm({
                    title: window._t('delete_backup'),
                    message: window._t('delete_backup_confirm'),
                    okText: window._t('delete'),
                    cancelText: window._t('cancel'),
                    danger: true
                });
                if (!ok) return;
                if (this.backupPreviewId === id) this.clearBackupSelection();
                this.postToHost('DELETE_BACKUP', { id });
            };
        });
        document.querySelectorAll('.btn-restore-backup').forEach(btn => {
            btn.onclick = async (e) => {
                e.stopPropagation();
                const id = btn.getAttribute('data-id');
                if (!id) return;
                const backupType = btn.getAttribute('data-backup-type');
                const isMods = backupType === 'mods' || id.startsWith('mods:');
                const ok = await window.appConfirm({
                    title: isMods ? window._t('restore_mods') : window._t('restore'),
                    message: isMods ? window._t('backup_restore_mods_confirm') : window._t('backup_restore_confirm'),
                    okText: window._t('restore'),
                    cancelText: window._t('cancel'),
                    danger: true
                });
                if (ok) this.postToHost('RESTORE_BACKUP', { id });
            };
        });
    }
}
