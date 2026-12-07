import { mountMeshViewer } from '../utils/meshViewer.js';

const t = (key, fallback, ...args) => {
  let out = fallback ?? key;
  if (typeof window._t === 'function') {
    const v = window._t(key, ...args);
    if (v && v !== key) out = v;
  }
  if (args.length) {
    args.forEach((a, i) => {
      out = String(out).replace(new RegExp(`\\{${i}\\}`, 'g'), String(a));
    });
  }
  return out;
};

const PAGE_SIZE = 200;
const PICKS_VIEW_ID = '__picks__';

const CATEGORY_LABELS = {
  bobbleheads: ['esp_cat_bobbleheads', 'Bobbleheads'],
  magazines: ['esp_cat_magazines', 'Magazines'],
  plans: ['esp_cat_plans', 'Plans'],
  plants: ['esp_cat_plants', 'Plants'],
  aid_food: ['esp_cat_aid_food', 'Aid & Food'],
  junk: ['esp_cat_junk', 'Junk & Misc'],
  weapons: ['esp_cat_weapons', 'Weapons'],
  loot_spots: ['esp_cat_loot_spots', 'Loot Spots'],
  loot_bags: ['esp_cat_loot_bags', 'Loot Bags'],
  camp_storage: ['esp_cat_camp_storage', 'CAMP Storage'],
  notes_holotapes: ['esp_cat_notes_holotapes', 'Notes & Holotapes'],
  clothes: ['esp_cat_clothes', 'Clothes'],
  vending: ['esp_cat_vending', 'Vending Machines'],
  workbenches: ['esp_cat_workbenches', 'Workbenches'],
  events: ['esp_cat_events', 'Events'],
  enemies: ['esp_cat_enemies', 'Enemies'],
  bosses: ['esp_cat_bosses', 'Bosses'],
  humans: ['esp_cat_humans', 'Human Enemies'],
  event_enemies: ['esp_cat_event_enemies', 'Event Enemies'],
  legendary_enemies: ['esp_cat_legendary_enemies', 'Legendary Enemies'],
  world_objects: ['esp_cat_world_objects', 'World Objects']
};

const RECORD_TYPE_LABELS = {
  MISC: ['esp_type_misc', 'Misc'],
  ALCH: ['esp_type_alch', 'Aid'],
  WEAP: ['esp_type_weap', 'Weapon'],
  BOOK: ['esp_type_book', 'Book'],
  NOTE: ['esp_type_note', 'Note'],
  KEYM: ['esp_type_keym', 'Key'],
  AMMO: ['esp_type_ammo', 'Ammo'],
  FLOR: ['esp_type_flor', 'Flora'],
  TREE: ['esp_type_tree', 'Tree'],
  CONT: ['esp_type_cont', 'Container'],
  FURN: ['esp_type_furn', 'Furniture'],
  ACTI: ['esp_type_acti', 'Activator'],
  MSTT: ['esp_type_mstt', 'Movable Static'],
  STAT: ['esp_type_stat', 'Static'],
  NPC_: ['esp_type_npc', 'NPC'],
  ARMO: ['esp_type_armo', 'Armor'],
  ARMA: ['esp_type_arma', 'Armor Addon'],
  OMOD: ['esp_type_omod', 'Mod'],
  CMPO: ['esp_type_cmpo', 'Component'],
  HDPT: ['esp_type_hdpt', 'Head Part'],
  OTFT: ['esp_type_otft', 'Outfit'],
  INGR: ['esp_type_ingr', 'Ingredient']
};

const LOOK_MODES = [
  { id: 'fill', key: 'esp_mode_fill', label: 'Solid' },
  { id: 'outline', key: 'esp_mode_outline', label: 'Outline' },
  { id: 'rim', key: 'esp_mode_rim', label: 'Rim' },
  { id: 'bright', key: 'esp_mode_bright', label: 'Bright' }
];

const MARKERS = [
  { id: 'none', key: 'esp_marker_none', label: 'None' },
  { id: 'beam', key: 'esp_marker_beam', label: 'Beam' },
  { id: 'arrow', key: 'esp_marker_arrow', label: 'Arrow' },
  { id: 'icon', key: 'esp_marker_icon', label: 'Icon' },
  { id: 'letter', key: 'esp_marker_letter', label: 'Letter' }
];

const MARKER_SCALE_MIN = 0.5;
const MARKER_SCALE_MAX = 4;
const MARKER_SCALE_DEFAULT = 1.5;
const MARKER_GAP_MIN = 0;
const MARKER_GAP_MAX = 512;
const MARKER_GAP_DEFAULT = 32;

/** Marker size scale. Legacy gap fractions under 0.5 become the default 1.5. */
function normalizeMarkerScale(value) {
  const n = Number(value);
  if (!Number.isFinite(n) || n < MARKER_SCALE_MIN) return MARKER_SCALE_DEFAULT;
  return Math.max(MARKER_SCALE_MIN, Math.min(MARKER_SCALE_MAX, n));
}

function normalizeMarkerGap(value) {
  const n = Number(value);
  if (!Number.isFinite(n)) return MARKER_GAP_DEFAULT;
  return Math.max(MARKER_GAP_MIN, Math.min(MARKER_GAP_MAX, n));
}

function normalizeMarkerOffset(look) {
  const num = (v) => {
    const n = Number(v);
    return Number.isFinite(n) ? n : 0;
  };
  return {
    markerOffsetX: num(look?.markerOffsetX ?? look?.MarkerOffsetX),
    markerOffsetY: num(look?.markerOffsetY ?? look?.MarkerOffsetY),
    markerOffsetZ: num(look?.markerOffsetZ ?? look?.MarkerOffsetZ),
    markerRotPitch: num(look?.markerRotPitch ?? look?.MarkerRotPitch),
    markerRotRoll: num(look?.markerRotRoll ?? look?.MarkerRotRoll),
    markerRotYaw: num(look?.markerRotYaw ?? look?.MarkerRotYaw)
  };
}

function defaultLook() {
  return {
    mode: 'fill',
    r: 0.15, g: 1, b: 0.35,
    alpha: 0.55, strength: 1,
    throughWalls: true,
    marker: 'none',
    markerHeight: MARKER_SCALE_DEFAULT,
    markerGap: MARKER_GAP_DEFAULT,
    markerText: '',
    markerSpin: true,
    markerFaceCamera: false,
    markerCenter: false,
    markerFont: 'block',
    markerOffsetX: 0,
    markerOffsetY: 0,
    markerOffsetZ: 0,
    markerRotPitch: 0,
    markerRotRoll: 0,
    markerRotYaw: 0
  };
}

function sanitizeMarkerText(value) {
  return String(value || '')
    .toUpperCase()
    .replace(/[^A-Z0-9 ]/g, '')
    .slice(0, 16);
}

const MARKER_FONTS = [
  { id: 'block', key: 'esp_font_block', label: 'Block' },
  { id: 'rounded', key: 'esp_font_rounded', label: 'Rounded' },
  { id: 'thin', key: 'esp_font_thin', label: 'Thin' }
];

function normalizeMarkerFont(value) {
  const f = String(value || '').trim().toLowerCase();
  return f === 'rounded' || f === 'thin' ? f : 'block';
}

function wrapDegrees(value) {
  let a = Number(value);
  if (!Number.isFinite(a)) return 0;
  a = ((a + 180) % 360 + 360) % 360 - 180;
  return a;
}

function catId(c) { return c?.id ?? c?.Id ?? ''; }
function catCount(c) {
  const n = c?.count ?? c?.Count;
  return Number.isFinite(Number(n)) ? Number(n) : 0;
}

function rangePercent(min, max, value) {
  const v = Number(value);
  const lo = Number(min);
  const hi = Number(max);
  if (!Number.isFinite(v) || !Number.isFinite(lo) || !Number.isFinite(hi) || hi <= lo) return 0;
  return Math.max(0, Math.min(100, ((v - lo) / (hi - lo)) * 100));
}

function sanitizeModBase(name) {
  return String(name || 'MyESP').replace(/[^\p{L}\p{N}_-]/gu, '') || 'Custom';
}

export class EspManager {
  constructor() {
    this.categories = [];
    this.entries = [];
    this.entryMap = new Map();
    this.detailEntry = null;
    this.selected = new Map();
    this.activeCategory = '';
    this.search = '';
    this.look = defaultLook();
    this.loading = false;
    this.querying = false;
    this.installed = [];
    this.projects = [];
    this.selectedEntryId = '';
    this.buildName = 'MyESP';
    this.totalMatches = 0;
    this.offset = 0;
    this.hasMore = false;
    this.entryCount = 0;
    this._previewRequest = 0;
    this._previewMesh = null;
    this._previewMeshPath = '';
    this._previewError = '';
    this._previewRequestKey = '';
    this._detailCache = new Map();
    this._previewCache = new Map();
    this._meshViewer = null;
    this._editorViewer = null;
    this._editorEl = null;
    this._draftLook = null;
    this._editorTool = 'move';
    this._editorKeyHandler = null;
    this._queryToken = 0;
    this._searchTimer = null;
    this._pendingOpenProject = false;
    this._pendingUninstall = false;
    this._pendingOpenMarkerEditor = false;
    this._espActionsMenuAbort = null;
    this._espActionsMenuIgnoreOutside = false;
    this._espContextAbort = null;
    this._espContextRootAbort = null;
    this.stealthOutlines = [];
    this._stealth = {
      exists: false,
      name: 'StealthOutline',
      color: '#FF0000',
      intensity: 1,
      outline: true,
      outlineWidth: 7,
      pattern: 'solid',
      backupExists: false,
      liveIsModded: false,
      archiveName: 'SeventySix - Shaders.ba2'
    };
    this._stealthUnlocked = this._readStealthUnlock();
    this._logoTaps = 0;
    this._logoTapAt = 0;
    document.addEventListener('click', (e) => this._onLogoTap(e));
  }

  _readStealthUnlock() {
    try { return localStorage.getItem('f76_esp_ux') === '1'; } catch { return false; }
  }

  _onLogoTap(e) {
    const logo = e.target?.closest?.('#app-logo');
    if (!logo || logo.classList.contains('theme-studio-logo-editable')) return;
    const now = Date.now();
    this._logoTaps = now - this._logoTapAt > 1500 ? 1 : this._logoTaps + 1;
    this._logoTapAt = now;
    if (this._logoTaps < 15) return;
    this._logoTaps = 0;
    this._stealthUnlocked = !this._stealthUnlocked;
    try { localStorage.setItem('f76_esp_ux', this._stealthUnlocked ? '1' : '0'); } catch {}
    this._applyStealthVisibility();
  }

  _applyStealthVisibility() {
    const hidden = !this._stealthUnlocked;
    document.getElementById('esp-action-stealth')?.toggleAttribute('hidden', hidden);
    document.getElementById('esp-stealth-list')?.toggleAttribute('hidden', hidden);
    if (hidden) document.getElementById('esp-stealth-close')?.click();
  }

  _createButtonLabel() {
    const n = this.selected.size;
    return n > 0
      ? t('esp_create_n', 'Create ESP ({0})', n)
      : t('esp_create', 'Create ESP');
  }

  _isSearching() {
    return !!(this.search && String(this.search).trim());
  }

  _isPicksView() {
    return this.activeCategory === PICKS_VIEW_ID;
  }

  _listTitle() {
    if (this._isSearching()) {
      return t('esp_search_results', 'Search: "{0}"', String(this.search).trim());
    }
    if (this._isPicksView()) {
      return t('esp_your_picks', 'Your Picks');
    }
    return this._categoryLabel(this.activeCategory) || t('esp_all', 'All');
  }

  _clearSearchUi() {
    this.search = '';
    const input = this.root?.querySelector('#esp-search');
    if (input) input.value = '';
    this._syncSearchClear();
  }

  _openCategory(catId) {
    this._clearSearchUi();
    this.activeCategory = catId || '';
    this.queryEntries({ reset: true });
    this._patchCategories();
    this._patchListHeader();
  }

  _categoryPickedCount(categoryId) {
    let n = 0;
    for (const [id, sel] of this.selected.entries()) {
      if (this._pickCategory(sel, id) === categoryId) n += 1;
    }
    return n;
  }

  _pickEntireCategory(categoryId) {
    if (!categoryId || categoryId === PICKS_VIEW_ID) return;
    window.chrome?.webview?.postMessage?.({
      type: 'ESP_MATCH_IDS',
      categories: [categoryId]
    });
  }

  _unpickCategory(categoryId) {
    if (!categoryId || categoryId === PICKS_VIEW_ID) return;
    for (const [id, sel] of [...this.selected.entries()]) {
      if (this._pickCategory(sel, id) === categoryId) this.selected.delete(id);
    }
    this._patchPicksAndList();
  }

  render() {
    const label = this._listTitle();
    const createLabel = this._createButtonLabel();
    return `
      <div class="mods-page esp-page esp-root animate-fade" id="esp-root">
        <div class="mods-toolbar">
          <div class="toolbar-left">
            <div class="search-box">
              <i data-lucide="search"></i>
              <input type="text" id="esp-search" placeholder="${this._escape(t('esp_search', 'Search items...'))}" value="${this._escape(this.search)}" autocomplete="off" spellcheck="false" />
              <button type="button" class="search-clear" id="esp-search-clear" title="${this._escape(t('clear_search', 'Clear'))}" aria-label="${this._escape(t('clear_search', 'Clear'))}" ${this.search ? '' : 'hidden'}>
                <i data-lucide="x"></i>
              </button>
            </div>
          </div>
          <div class="tool-buttons mods-toolbar-actions">
            <button type="button" class="btn-secondary btn-deploy-primary ${this.selected.size === 0 ? 'esp-build--empty' : ''}" id="esp-build" ${this.loading ? 'disabled' : ''}>
              <i data-lucide="package-plus"></i>
              <span id="esp-build-label">${this._escape(createLabel)}</span>
            </button>
            <div class="mods-actions-menu-wrap">
              <button type="button" class="btn-secondary mods-actions-trigger" id="esp-actions" aria-haspopup="true" aria-expanded="false" title="${this._escape(t('actions', 'Actions'))}">
                <i data-lucide="more-horizontal"></i>
              </button>
              <div class="mods-actions-dropdown" id="esp-actions-dropdown" hidden>
                <button type="button" class="mods-actions-item" id="esp-action-scan">
                  <i data-lucide="radar"></i>
                  <span>${t('esp_scan', 'Scan Game')}</span>
                </button>
                <button type="button" class="mods-actions-item" id="esp-action-refresh">
                  <i data-lucide="refresh-cw"></i>
                  <span>${t('esp_refresh', 'Reload Catalog')}</span>
                </button>
                <div class="mods-actions-divider" role="separator"></div>
                <button type="button" class="mods-actions-item" id="esp-action-rename">
                  <i data-lucide="pencil"></i>
                  <span>${t('esp_rename', 'Rename ESP…')}</span>
                </button>
                <button type="button" class="mods-actions-item" id="esp-action-import">
                  <i data-lucide="download"></i>
                  <span>${t('esp_import', 'Import .ba2')}</span>
                </button>
                <button type="button" class="mods-actions-item" id="esp-action-stealth" ${this._stealthUnlocked ? '' : 'hidden'}>
                  <i data-lucide="eye"></i>
                  <span>${t('esp_stealth_outline', 'Stealth Outline')}</span>
                </button>
                <button type="button" class="mods-actions-item" id="esp-action-save">
                  <i data-lucide="save"></i>
                  <span>${t('esp_save_project', 'Save Project')}</span>
                </button>
                <button type="button" class="mods-actions-item" id="esp-action-open">
                  <i data-lucide="folder-open"></i>
                  <span>${t('esp_open_project', 'Open Project')}</span>
                </button>
                <div class="mods-actions-divider" role="separator"></div>
                <button type="button" class="mods-actions-item" id="esp-action-select-visible">
                  <i data-lucide="check-square"></i>
                  <span>${t('esp_select_visible', 'Select Visible')}</span>
                </button>
                <button type="button" class="mods-actions-item" id="esp-action-clear">
                  <i data-lucide="x-square"></i>
                  <span>${t('esp_clear', 'Clear Picks')}</span>
                </button>
                <div class="mods-actions-divider" role="separator"></div>
                <button type="button" class="mods-actions-item danger" id="esp-action-uninstall">
                  <i data-lucide="trash-2"></i>
                  <span>${t('esp_uninstall', 'Uninstall...')}</span>
                </button>
              </div>
            </div>
          </div>
        </div>

        <div class="esp-layout">
          <aside class="esp-sidebar">
            <div class="esp-cat-list" id="esp-cat-list">${this._renderCategories()}</div>
            <div class="esp-stealth-list" id="esp-stealth-list" ${this._stealthUnlocked ? '' : 'hidden'}>${this._renderStealthOutlines()}</div>
          </aside>

          <section class="esp-list-pane">
            <div class="esp-list-header">
              <span class="esp-list-title">${this._escape(label)} (${this.totalMatches})</span>
            </div>
            <div class="esp-entry-list" id="esp-entry-list">${this._renderEntries()}</div>
          </section>

          <section class="esp-detail-pane">
            ${this._renderDetails()}
            ${this._renderLookEditor()}
          </section>
        </div>
      </div>
    `;
  }

  onMount() {
    this.root = document.querySelector('#esp-root');
    if (!this.root) return;
    try { window.lucide?.createIcons({ nodes: [this.root] }); } catch {}

    this.root.querySelector('#esp-search')?.addEventListener('input', (e) => {
      this.search = e.target.value || '';
      this._syncSearchClear();
      clearTimeout(this._searchTimer);
      this._searchTimer = setTimeout(() => {
        this._patchCategories();
        this._patchListHeader();
        this.queryEntries({ reset: true });
      }, 200);
    });
    this.root.querySelector('#esp-search-clear')?.addEventListener('click', () => {
      this._clearSearchUi();
      this._patchCategories();
      this._patchListHeader();
      this.queryEntries({ reset: true });
    });
    this.root.querySelector('#esp-build')?.addEventListener('click', () => this._createEspFlow());

    this._mountEspActionsMenu();
    this._mountEspContextMenu();
    this._bindCategoryRows();
    this._bindEntryRows();
    this._bindLookEditor();
    this._bindParts();
    this._bindScroll();
    this._mountPreview();

    if (this.categories.length === 0 && !this.loading) this.scan(false);
    else if (this.categories.length && this.entries.length === 0) this.queryEntries({ reset: true });

    this._bindStealthList();

    window.chrome?.webview?.postMessage?.({ type: 'ESP_LIST_INSTALLED' });
    window.chrome?.webview?.postMessage?.({ type: 'ESP_LIST_PROJECTS' });
    window.chrome?.webview?.postMessage?.({ type: 'ESP_STEALTH_LIST' });
  }

  handleMessage(data) {
    if (!data?.type) return;
    switch (data.type) {
      case 'ESP_STATUS':
        this._status(data.text || '', 'info');
        break;
      case 'ESP_CATALOG_RESET':
        this._resetCatalog();
        break;
      case 'ESP_CATALOG':
        this.loading = false;
        if (!data.ok) {
          this._status(data.error || 'Catalog failed', 'error');
          return;
        }
        this.categories = data.categories || [];
        this.entryCount = data.entryCount || 0;
        if (!this.activeCategory && this.categories[0]) this.activeCategory = catId(this.categories[0]);
        this._rerender();
        this._status(t('esp_catalog_loaded', 'Catalog ready ({0} entries)', this.entryCount), 'success');
        this.queryEntries({ reset: true });
        break;
      case 'ESP_QUERY_RESULT':
        if (data.token != null && data.token !== this._queryToken) return;
        this.querying = false;
        if (!data.ok) {
          this._status(data.error || 'Query failed', 'error');
          return;
        }
        this.totalMatches = data.total || 0;
        this.hasMore = !!data.hasMore;
        this.offset = (data.offset || 0) + (data.entries?.length || 0);
        if (data.append) {
          this.entries = this.entries.concat(data.entries || []);
        } else {
          this.entries = data.entries || [];
        }
        for (const e of data.entries || []) {
          this.entryMap.set(e.id, { ...this.entryMap.get(e.id), ...e });
          const sel = this.selected.get(e.id);
          if (sel && !sel.category && e.category) sel.category = e.category;
        }
        this._patchListHeader();
        this._patchEntryList();
        break;
      case 'ESP_MATCH_IDS':
        if (data.ok) {
          const matches = Array.isArray(data.matches) && data.matches.length
            ? data.matches
            : (data.entryIds || []).map((id) => ({ id, category: '' }));
          for (const m of matches) {
            const id = m.id || m.Id || m;
            const category = m.category || m.Category || '';
            this._selectEntry(id, true, { category });
          }
          this._patchPicksAndList();
        } else {
          this._status(data.error || 'Match failed', 'error');
        }
        break;
      case 'ESP_ENTRY_RESULT':
        if (!data.ok || !data.entry) break;
        if (this._detailCache.size >= 64) {
          const firstKey = this._detailCache.keys().next().value;
          if (firstKey !== undefined) this._detailCache.delete(firstKey);
        }
        this._detailCache.set(data.entry.id, data.entry);
        this.entryMap.set(data.entry.id, { ...this.entryMap.get(data.entry.id), ...data.entry });
        {
          const sel = this.selected.get(data.entry.id);
          if (sel && !sel.category && data.entry.category) sel.category = data.entry.category;
        }
        if (data.entry.id !== this.selectedEntryId) break;
        this.detailEntry = data.entry;
        this._patchDetails();
        this._bindParts();
        this._requestPreviewMesh(data.entry);
        break;
      case 'ESP_PREVIEW_MESH_RESULT':
        if (data.requestId != null && data.requestId === this._stealthPreviewRequest) {
          this._mountStealthMesh(data);
          break;
        }
        if (data.requestId != null && data.requestId !== this._previewRequest) break;
        if (!data.ok || !data.mesh) {
          this._previewMesh = null;
          this._previewError = data.error || t('esp_preview_failed', 'Mesh preview unavailable.');
          this._disposePreview();
          this._patchPreviewStage();
          this._pendingOpenMarkerEditor = false;
          break;
        }
        if (this._previewRequestKey) {
          if (this._previewCache.size >= 32) {
            const firstKey = this._previewCache.keys().next().value;
            if (firstKey !== undefined) this._previewCache.delete(firstKey);
          }
          this._previewCache.set(this._previewRequestKey, data.mesh);
        }
        this._previewError = '';
        this._previewMesh = data.mesh;
        this._mountPreview();
        if (this._pendingOpenMarkerEditor) {
          this._pendingOpenMarkerEditor = false;
          this._openMarkerEditor();
        }
        break;
      case 'ESP_BUILD_RESULT':
        this.loading = false;
        if (data.ok) {
          const modKey = data.modKey || data.ba2Path || '';
          const short = modKey ? String(modKey).split(/[/\\]/).pop() : this._espFileName();
          this._status(
            t('esp_build_in_ba2_studio', '{0} is ready in BA2 Studio. Enable it to add it to your mod list.', short),
            'success'
          );
          window.chrome?.webview?.postMessage?.({ type: 'ESP_LIST_INSTALLED' });
        } else {
          this._status(data.error || 'Build failed', 'error');
        }
        this._patchPicksCount();
        break;
      case 'ESP_INSTALLED':
        this.installed = data.mods || [];
        if (this._pendingUninstall) {
          this._pendingUninstall = false;
          this._showUninstallDialog();
        }
        break;
      case 'ESP_PROJECTS':
        this.projects = data.projects || [];
        if (this._pendingOpenProject) {
          this._pendingOpenProject = false;
          this._showOpenProjectDialog();
        }
        break;
      case 'ESP_PROJECT':
        if (data.ok && data.project) this._applyProject(data.project);
        else {
          this._status(t('esp_project_missing', 'Project not found'), 'error');
        }
        break;
      case 'ESP_IMPORT_RESULT':
        if (data.ok) {
          const ids = data.matchedEntryIds || [];
          const hex = typeof data.detectedColor === 'string' && /^#[0-9a-f]{6}$/i.test(data.detectedColor)
            ? data.detectedColor.toLowerCase()
            : null;
          if (hex) {
            const r = parseInt(hex.slice(1, 3), 16) / 255;
            const g = parseInt(hex.slice(3, 5), 16) / 255;
            const b = parseInt(hex.slice(5, 7), 16) / 255;
            this.look = { ...this.look, r, g, b };
          }
          for (const id of ids) this._selectEntry(id, true);
          this._patchPicksAndList();
          if (hex) {
            this._patchLookEditor();
            this._syncPreviewLook();
          }
          if (this._pendingEditImport && ids.length > 0) {
            this._pendingEditImport = false;
            this.activeCategory = PICKS_VIEW_ID;
            this.queryEntries({ reset: true });
          } else {
            this._pendingEditImport = false;
          }
          this._status(
            t('esp_import_done', 'Matched {0} entries ({1} unmatched meshes)', ids.length, (data.unmatchedMeshes || []).length),
            'success'
          );
        } else {
          this._pendingEditImport = false;
          this._status(data.error || 'Import failed', 'error');
        }
        break;
      case 'ESP_SHADER_IMPORT_CONFIRM':
        this._confirmShaderImport(data);
        break;
      case 'ESP_STEALTH_STATE':
        this._applyStealthState(data);
        break;
      case 'ESP_STEALTH_LIST_RESULT':
        this.stealthOutlines = Array.isArray(data.items) ? data.items : [];
        this._refreshStealthList();
        break;
      default:
        break;
    }
  }

  importMod(modKey) {
    if (!modKey) return;
    const base = String(modKey)
      .replace(/\\/g, '/')
      .split('/')
      .pop()
      .replace(/\.ba2$/i, '')
      .replace(/^ESP_/i, '');
    if (base) {
      this.buildName = sanitizeModBase(base);
    }
    this.selected.clear();
    this._pendingEditImport = true;
    this._patchPicksAndList();
    window.chrome?.webview?.postMessage?.({ type: 'ESP_IMPORT_BA2', path: modKey });
  }

  _resetCatalog() {
    this.categories = [];
    this.entries = [];
    this.entryMap = new Map();
    this._detailCache.clear();
    this._previewCache.clear();
    this.detailEntry = null;
    this.selectedEntryId = '';
    this.activeCategory = '';
    this.totalMatches = 0;
    this.entryCount = 0;
    this.offset = 0;
    this.hasMore = false;
    this._queryToken++;
    this.querying = false;
    this.loading = false;
    if (window.app?.currentSection !== 'esp') return;
    this._rerender();
  }

  scan(force) {
    this.loading = true;
    this._status(t('esp_scanning', 'Scanning...'), 'info');
    window.chrome?.webview?.postMessage?.({
      type: force ? 'ESP_SCAN_CATALOG' : 'ESP_GET_CATALOG',
      force: !!force
    });
  }

  queryEntries({ reset = false, append = false } = {}) {
    if (reset) {
      this.offset = 0;
      this.entries = [];
      this.hasMore = false;
      this.totalMatches = 0;
    }
    const token = ++this._queryToken;
    this.querying = true;
    const searching = this._isSearching();
    const picksView = this._isPicksView();
    const payload = {
      type: 'ESP_QUERY',
      token,
      category: searching || picksView ? '' : (this.activeCategory || ''),
      search: this.search || '',
      offset: append ? this.offset : 0,
      limit: PAGE_SIZE,
      append: !!append
    };
    if (picksView) payload.ids = [...this.selected.keys()];
    window.chrome?.webview?.postMessage?.(payload);
  }

  build() {
    if (this.selected.size === 0) return;
    this.loading = true;
    this._status(t('esp_building', 'Building...'), 'info');
    const items = [];
    for (const [entryId, sel] of this.selected.entries()) {
      items.push({
        entryId,
        partIds: sel.partIds ? [...sel.partIds] : null,
        look: sel.look || null
      });
    }
    window.chrome?.webview?.postMessage?.({
      type: 'ESP_BUILD',
      request: {
        name: this.buildName || 'MyESP',
        defaultLook: this.look,
        items
      }
    });
  }

  async saveProject() {
    const name = await window.appPrompt?.({
      compact: true,
      title: t('esp_save_project', 'Save Project'),
      promptLabel: t('esp_project_name_prompt', 'Project Name'),
      defaultValue: this.buildName || 'MyESP',
      okText: t('save', 'Save'),
      maxLength: 120
    });
    if (!name) return;
    const items = [];
    for (const [entryId, sel] of this.selected.entries()) {
      items.push({
        entryId,
        partIds: sel.partIds ? [...sel.partIds] : null,
        look: sel.look || null,
        category: sel.category || null
      });
    }
    window.chrome?.webview?.postMessage?.({
      type: 'ESP_SAVE_PROJECT',
      project: {
        name,
        request: {
          name: this.buildName,
          defaultLook: this.look,
          items
        }
      }
    });
  }

  openProject() {
    if (!this.projects.length) {
      this._pendingOpenProject = true;
      window.chrome?.webview?.postMessage?.({ type: 'ESP_LIST_PROJECTS' });
      return;
    }
    this._showOpenProjectDialog();
  }

  async _showOpenProjectDialog() {
    if (!this.projects.length) {
      await window.appConfirm?.({
        compact: true,
        title: t('esp_open_project', 'Open Project'),
        message: t('esp_no_projects', 'No saved projects yet.'),
        okText: t('ok', 'OK'),
        cancelText: t('cancel', 'Cancel')
      });
      return;
    }
    const name = await window.appPrompt?.({
      compact: true,
      title: t('esp_open_project', 'Open Project'),
      promptLabel: t('esp_open_prompt', 'Project'),
      choices: this.projects.map((p) => ({ value: p, label: p })),
      defaultValue: this.projects[0],
      okText: t('open', 'Open')
    });
    if (!name) return;
    window.chrome?.webview?.postMessage?.({ type: 'ESP_LOAD_PROJECT', name });
  }

  _applyStealthState(data) {
    if (!data) return;
    this._stealth = {
      exists: !!data.exists,
      name: data.name || this._stealth.name || 'StealthOutline',
      color: data.color || this._stealth.color || '#FF0000',
      intensity: Number.isFinite(Number(data.intensity)) ? Number(data.intensity) : (this._stealth.intensity || 1),
      outline: data.outline !== undefined ? !!data.outline : this._stealth.outline !== false,
      outlineWidth: Number.isFinite(Number(data.outlineWidth)) ? Number(data.outlineWidth) : (this._stealth.outlineWidth || 7),
      pattern: this._normalizeStealthPattern(data.pattern !== undefined ? data.pattern : this._stealth.pattern),
      backupExists: !!data.backupExists,
      liveIsModded: !!data.liveIsModded,
      archiveName: data.archiveName || 'SeventySix - Shaders.ba2'
    };
    if (data.error) this._status(data.error, 'error');
    else if (data.applied === true) {
      this._status(t('esp_stealth_applied', 'Stealth outline installed.'), 'success');
    }
    if (document.getElementById('esp-stealth-dialog')) this._syncStealthDialog();
  }

  openStealthOutline(opts = {}) {
    const msg = { type: 'ESP_STEALTH_GET' };
    if (opts.name) {
      msg.name = opts.name;
      if (opts.modKey) msg.modKey = opts.modKey;
    } else if (opts.isNew) {
      msg.isNew = true;
    }
    window.chrome?.webview?.postMessage?.(msg);
    this._showStealthDialog();
  }

  _renderStealthOutlines() {
    const items = this.stealthOutlines || [];
    const rows = items.map((o) => {
      const hex = this._normalizeStealthHex(o.color) || '#FF0000';
      return `
      <div class="esp-stealth-row" data-stealth-key="${this._escape(o.modKey || '')}" data-stealth-name="${this._escape(o.name || '')}">
        <button type="button" class="esp-stealth-row-open" data-stealth-edit title="${this._escape(t('esp_stealth_edit', 'Edit'))}">
          <span class="esp-stealth-row-dot" style="--swatch:${this._escape(hex)}"></span>
          <span class="esp-stealth-row-name">${this._escape(o.name || o.file || '')}</span>
          ${o.enabled ? `<span class="esp-stealth-row-on">${this._escape(t('esp_stealth_on', 'On'))}</span>` : ''}
        </button>
        <button type="button" class="esp-stealth-row-del" data-stealth-delete title="${this._escape(t('esp_stealth_delete', 'Delete'))}" aria-label="${this._escape(t('esp_stealth_delete', 'Delete'))}"><i data-lucide="trash-2"></i></button>
      </div>`;
    }).join('');
    return `
      <div class="esp-stealth-list-head">
        <span>${this._escape(t('esp_stealth_list_title', 'Stealth Outlines'))}</span>
        <button type="button" class="esp-stealth-new" data-stealth-new title="${this._escape(t('esp_stealth_new', 'New Outline'))}" aria-label="${this._escape(t('esp_stealth_new', 'New Outline'))}"><i data-lucide="plus"></i></button>
      </div>
      ${rows || `<div class="esp-stealth-list-empty">${this._escape(t('esp_stealth_list_empty', 'No stealth outlines yet.'))}</div>`}`;
  }

  _refreshStealthList() {
    const el = this.root?.querySelector('#esp-stealth-list');
    if (!el) return;
    el.innerHTML = this._renderStealthOutlines();
    try { window.lucide?.createIcons?.(); } catch {}
  }

  _bindStealthList() {
    const el = this.root?.querySelector('#esp-stealth-list');
    if (!el || el._stealthBound) return;
    el._stealthBound = true;
    el.addEventListener('click', async (e) => {
      if (e.target.closest('[data-stealth-new]')) {
        this.openStealthOutline({ isNew: true });
        return;
      }
      const row = e.target.closest('.esp-stealth-row');
      if (!row) return;
      const modKey = row.getAttribute('data-stealth-key') || '';
      const name = row.getAttribute('data-stealth-name') || '';
      if (e.target.closest('[data-stealth-delete]')) {
        const ok = await window.appConfirm?.({
          compact: true,
          title: t('esp_stealth_delete', 'Delete'),
          message: t('esp_stealth_delete_confirm', 'Delete the stealth outline "{0}"? If it is on, the original game shaders are restored.', name),
          okText: t('esp_stealth_delete', 'Delete'),
          cancelText: t('cancel', 'Cancel')
        });
        if (ok !== true) return;
        window.chrome?.webview?.postMessage?.({ type: 'ESP_STEALTH_DELETE', modKey });
        return;
      }
      if (e.target.closest('[data-stealth-edit]')) {
        this.openStealthOutline({ name, modKey });
      }
    });
  }

  _stealthSwatches() {
    return [
      { id: 'red', hex: '#FF0000', label: t('esp_stealth_red', 'Red') },
      { id: 'green', hex: '#00FF00', label: t('esp_stealth_green', 'Green') },
      { id: 'cyan', hex: '#00FFFF', label: t('esp_stealth_cyan', 'Cyan') },
      { id: 'yellow', hex: '#FFFF00', label: t('esp_stealth_yellow', 'Yellow') },
      { id: 'magenta', hex: '#FF00FF', label: t('esp_stealth_magenta', 'Magenta') },
      { id: 'white', hex: '#FFFFFF', label: t('esp_stealth_white', 'White') }
    ];
  }

  _normalizeStealthPattern(value) {
    return String(value || '').toLowerCase() === 'damascus' ? 'damascus' : 'solid';
  }

  _stealthPatterns() {
    return [
      { id: 'solid', label: t('esp_stealth_pattern_solid', 'Solid') },
      { id: 'damascus', label: t('esp_stealth_pattern_damascus', 'Damascus') }
    ];
  }

  _normalizeStealthHex(value) {
    let s = String(value || '').trim();
    if (!s.startsWith('#')) s = `#${s}`;
    if (/^#[0-9a-fA-F]{3}$/.test(s)) {
      s = `#${s[1]}${s[1]}${s[2]}${s[2]}${s[3]}${s[3]}`;
    }
    if (!/^#[0-9a-fA-F]{6}$/.test(s)) return null;
    return s.toUpperCase();
  }

  _showStealthDialog() {
    document.getElementById('esp-stealth-dialog')?.remove();
    const s = this._stealth;
    const swatches = this._stealthSwatches().map((sw) => `
      <button type="button" class="esp-stealth-swatch ${String(s.color).toUpperCase() === sw.hex ? 'is-active' : ''}"
        data-hex="${sw.hex}" title="${this._escape(sw.label)}" style="--swatch:${sw.hex}" aria-label="${this._escape(sw.label)}"></button>
    `).join('');
    const activePattern = this._normalizeStealthPattern(s.pattern);
    const patterns = this._stealthPatterns().map((p) => `
      <button type="button" class="esp-stealth-pattern ${activePattern === p.id ? 'is-active' : ''}" role="radio"
        aria-checked="${activePattern === p.id ? 'true' : 'false'}" data-pattern="${p.id}">${this._escape(p.label)}</button>
    `).join('');
    const overlay = document.createElement('div');
    overlay.id = 'esp-stealth-dialog';
    overlay.className = 'esp-stealth-overlay';
    const hexValue = this._escape(this._normalizeStealthHex(s.color) || '#FF0000');
    const outlineOn = s.outline !== false;
    overlay.innerHTML = `
      <div class="esp-stealth-panel" role="dialog" aria-modal="true" aria-labelledby="esp-stealth-title">
        <div class="esp-stealth-header">
          <div class="esp-stealth-title">
            <span class="esp-stealth-title-icon"><i data-lucide="eye-off"></i></span>
            <h3 id="esp-stealth-title">${t('esp_stealth_outline', 'Stealth Outline')}</h3>
          </div>
          <button type="button" class="esp-stealth-close" id="esp-stealth-close" aria-label="${this._escape(t('close', 'Close'))}"><i data-lucide="x"></i></button>
        </div>
        <div class="esp-stealth-body">
          <div class="esp-stealth-preview">
            <div class="esp-preview-stage esp-stealth-stage" id="esp-stealth-stage"></div>
            <p class="esp-stealth-help"><i data-lucide="info"></i><span>${t('esp_stealth_help', "Built from your game's SeventySix - Shaders.ba2. The color only shows on players and NPCs while they are cloaked by a Stealth Boy.")}</span></p>
          </div>
          <div class="esp-stealth-group">
            <div class="esp-stealth-field">
              <label class="esp-stealth-label" for="esp-stealth-name">${t('esp_project_name_prompt', 'Mod Name')}</label>
              <input type="text" id="esp-stealth-name" maxlength="80" value="${this._escape(s.name || 'StealthOutline')}" spellcheck="false" />
            </div>
            <div class="esp-stealth-field">
              <span class="esp-stealth-label">${t('esp_stealth_color', 'Outline Color')}</span>
              <div class="esp-stealth-color-row">
                <div class="esp-stealth-swatches" id="esp-stealth-swatches">${swatches}</div>
                <div class="esp-stealth-hex-row">
                  <input type="color" id="esp-stealth-color-picker" value="${hexValue}" />
                  <input type="text" id="esp-stealth-hex" maxlength="7" value="${hexValue}" spellcheck="false" />
                </div>
              </div>
            </div>
          </div>
          <div class="esp-stealth-group">
            <div class="esp-stealth-field">
              <div class="esp-stealth-label-row">
                <label class="esp-stealth-label" for="esp-stealth-intensity">${t('esp_stealth_intensity', 'Intensity')}</label>
                <span class="esp-stealth-value" id="esp-stealth-intensity-val">${Number(s.intensity).toFixed(1)}</span>
              </div>
              <input type="range" class="tweak-range" id="esp-stealth-intensity" min="1" max="4" step="0.1" value="${Number(s.intensity) || 1}" />
            </div>
            <div class="esp-stealth-toggle-row">
              <span>${t('esp_stealth_outline_toggle', 'Outline Around Cloaked Characters')}</span>
              <label class="switch">
                <input type="checkbox" id="esp-stealth-outline" ${outlineOn ? 'checked' : ''} />
                <span class="slider"></span>
              </label>
            </div>
            <div class="esp-stealth-field esp-stealth-width-field ${outlineOn ? '' : 'is-disabled'}" id="esp-stealth-width-field">
              <div class="esp-stealth-label-row">
                <label class="esp-stealth-label" for="esp-stealth-width">${t('esp_stealth_outline_width', 'Outline Thickness')}</label>
                <span class="esp-stealth-value" id="esp-stealth-width-val">${Number(s.outlineWidth) || 7}</span>
              </div>
              <input type="range" class="tweak-range" id="esp-stealth-width" min="1" max="7" step="1" value="${Number(s.outlineWidth) || 7}" ${outlineOn ? '' : 'disabled'} />
            </div>
            <div class="esp-stealth-field">
              <span class="esp-stealth-label">${t('esp_stealth_pattern', 'Pattern')}</span>
              <div class="esp-stealth-patterns" id="esp-stealth-patterns" role="radiogroup">${patterns}</div>
            </div>
          </div>
        </div>
        <div class="esp-stealth-footer">
          <button type="button" class="btn-secondary" id="esp-stealth-restore" ${s.backupExists || s.liveIsModded ? '' : 'disabled'}>${t('esp_stealth_restore', 'Restore Original')}</button>
          <button type="button" class="btn primary" id="esp-stealth-apply">${this._stealthApplyLabel()}</button>
        </div>
      </div>
    `;
    document.body.appendChild(overlay);
    try { window.lucide?.createIcons?.(); } catch {}
    overlay.querySelectorAll('input[type="range"]').forEach((r) => this._paintStealthRange(r));
    this._requestStealthMesh();

    const close = () => {
      try { this._stealthViewer?.dispose?.(); } catch {}
      this._stealthViewer = null;
      overlay.remove();
    };
    overlay.addEventListener('click', (e) => { if (e.target === overlay) close(); });
    overlay.querySelector('#esp-stealth-close')?.addEventListener('click', close);
    overlay.querySelector('#esp-stealth-swatches')?.addEventListener('click', (e) => {
      const btn = e.target.closest('[data-hex]');
      if (!btn) return;
      this._stealth.color = btn.getAttribute('data-hex');
      this._syncStealthDialog();
    });
    const hexInput = overlay.querySelector('#esp-stealth-hex');
    const picker = overlay.querySelector('#esp-stealth-color-picker');
    hexInput?.addEventListener('change', () => {
      const hex = this._normalizeStealthHex(hexInput.value);
      if (!hex) {
        this._status(t('esp_stealth_bad_color', 'Use a hex color like #00FF00.'), 'error');
        return;
      }
      this._stealth.color = hex;
      this._syncStealthDialog();
    });
    picker?.addEventListener('input', () => {
      this._stealth.color = this._normalizeStealthHex(picker.value) || this._stealth.color;
      this._syncStealthDialog();
    });
    const intens = overlay.querySelector('#esp-stealth-intensity');
    intens?.addEventListener('input', () => {
      this._stealth.intensity = Number(intens.value) || 1;
      const label = overlay.querySelector('#esp-stealth-intensity-val');
      if (label) label.textContent = Number(this._stealth.intensity).toFixed(1);
      this._paintStealthRange(intens);
      this._syncStealthLook();
    });
    overlay.querySelector('#esp-stealth-apply')?.addEventListener('click', () => {
      const hex = this._normalizeStealthHex(this._stealth.color);
      if (!hex) {
        this._status(t('esp_stealth_bad_color', 'Use a hex color like #00FF00.'), 'error');
        return;
      }
      const name = (overlay.querySelector('#esp-stealth-name')?.value || '').trim() || 'StealthOutline';
      this._stealth.name = name;
      this._status(t('esp_building', 'Building...'), 'info');
      window.chrome?.webview?.postMessage?.({
        type: 'ESP_STEALTH_APPLY',
        name,
        color: hex,
        intensity: Number(this._stealth.intensity) || 1,
        outline: this._stealth.outline !== false,
        outlineWidth: Number(this._stealth.outlineWidth) || 7,
        pattern: this._normalizeStealthPattern(this._stealth.pattern)
      });
    });
    overlay.querySelector('#esp-stealth-outline')?.addEventListener('change', (e) => {
      this._stealth.outline = !!e.target.checked;
      this._syncStealthDialog();
    });
    overlay.querySelector('#esp-stealth-patterns')?.addEventListener('click', (e) => {
      const btn = e.target.closest('[data-pattern]');
      if (!btn) return;
      this._stealth.pattern = this._normalizeStealthPattern(btn.getAttribute('data-pattern'));
      this._syncStealthDialog();
    });
    overlay.querySelector('#esp-stealth-width')?.addEventListener('input', (e) => {
      this._stealth.outlineWidth = Number(e.target.value) || 7;
      this._syncStealthDialog();
    });
    overlay.querySelector('#esp-stealth-name')?.addEventListener('input', (e) => {
      this._stealth.name = e.target.value;
      const apply = overlay.querySelector('#esp-stealth-apply');
      const existing = (this.stealthOutlines || []).some((o) =>
        String(o.name || '').toLowerCase() === String(e.target.value || '').trim().toLowerCase());
      this._stealth.exists = existing;
      if (apply) apply.textContent = this._stealthApplyLabel();
    });
    overlay.querySelector('#esp-stealth-restore')?.addEventListener('click', async () => {
      const ok = await window.appConfirm?.({
        compact: true,
        title: t('esp_stealth_restore', 'Restore Original'),
        message: t('esp_stealth_restore_confirm', 'Remove the stealth outline replacement and restore the original game shaders archive?'),
        okText: t('esp_stealth_restore', 'Restore Original'),
        cancelText: t('cancel', 'Cancel')
      });
      if (ok !== true) return;
      window.chrome?.webview?.postMessage?.({ type: 'ESP_STEALTH_RESTORE' });
      window.chrome?.webview?.postMessage?.({ type: 'ESP_STEALTH_LIST' });
    });
  }

  _stealthApplyLabel() {
    return this._stealth?.exists
      ? t('esp_stealth_save', 'Save Changes')
      : t('esp_create', 'Create ESP');
  }

  _syncStealthDialog() {
    const overlay = document.getElementById('esp-stealth-dialog');
    if (!overlay) return;
    const s = this._stealth;
    const hex = this._normalizeStealthHex(s.color) || '#FF0000';
    s.color = hex;
    this._syncStealthLook();
    const hexInput = overlay.querySelector('#esp-stealth-hex');
    const picker = overlay.querySelector('#esp-stealth-color-picker');
    if (hexInput && hexInput.value.toUpperCase() !== hex) hexInput.value = hex;
    if (picker && picker.value.toUpperCase() !== hex.toLowerCase()) picker.value = hex;
    overlay.querySelectorAll('.esp-stealth-swatch').forEach((btn) => {
      btn.classList.toggle('is-active', (btn.getAttribute('data-hex') || '').toUpperCase() === hex);
    });
    const intens = overlay.querySelector('#esp-stealth-intensity');
    const intensVal = overlay.querySelector('#esp-stealth-intensity-val');
    if (intens && Number(intens.value) !== Number(s.intensity)) intens.value = String(s.intensity);
    if (intensVal) intensVal.textContent = Number(s.intensity).toFixed(1);
    this._paintStealthRange(intens);
    const restore = overlay.querySelector('#esp-stealth-restore');
    if (restore) restore.disabled = !(s.backupExists || s.liveIsModded);
    const nameInput = overlay.querySelector('#esp-stealth-name');
    if (nameInput && document.activeElement !== nameInput && nameInput.value !== (s.name || '')) nameInput.value = s.name || '';
    const pattern = this._normalizeStealthPattern(s.pattern);
    overlay.querySelectorAll('.esp-stealth-pattern').forEach((btn) => {
      const on = btn.getAttribute('data-pattern') === pattern;
      btn.classList.toggle('is-active', on);
      btn.setAttribute('aria-checked', on ? 'true' : 'false');
    });
    const outlineBox = overlay.querySelector('#esp-stealth-outline');
    if (outlineBox) outlineBox.checked = s.outline !== false;
    const width = overlay.querySelector('#esp-stealth-width');
    if (width) {
      width.disabled = s.outline === false;
      if (Number(width.value) !== Number(s.outlineWidth)) width.value = String(s.outlineWidth);
      this._paintStealthRange(width);
    }
    overlay.querySelector('#esp-stealth-width-field')?.classList.toggle('is-disabled', s.outline === false);
    const widthVal = overlay.querySelector('#esp-stealth-width-val');
    if (widthVal) widthVal.textContent = String(Number(s.outlineWidth) || 7);
    const apply = overlay.querySelector('#esp-stealth-apply');
    if (apply) apply.textContent = this._stealthApplyLabel();
  }

  _paintStealthRange(input) {
    if (!input) return;
    const min = Number(input.min) || 0;
    const max = Number(input.max) || 100;
    const pct = max > min ? ((Number(input.value) - min) / (max - min)) * 100 : 0;
    input.style.setProperty('--value', `${Math.min(100, Math.max(0, pct))}%`);
  }

  _stealthLook() {
    const rgb = this._fromHex(this._normalizeStealthHex(this._stealth.color) || '#FF0000');
    const intensity = Number(this._stealth.intensity) || 1;
    // Matches the game shader: body = 0.545 * scene + 0.455 * color, outline = color * intensity.
    return {
      mode: 'stealth',
      r: rgb.r,
      g: rgb.g,
      b: rgb.b,
      alpha: 0.455,
      strength: intensity,
      outline: this._stealth.outline !== false,
      outlineWidth: Number(this._stealth.outlineWidth) || 7,
      pattern: this._normalizeStealthPattern(this._stealth.pattern),
      marker: 'none'
    };
  }

  _syncStealthLook() {
    this._stealthViewer?.setLook?.(this._stealthLook());
  }

  _requestStealthMesh() {
    this._stealthPreviewRequest = (this._stealthPreviewRequest || 0) - 1;
    const stage = document.getElementById('esp-stealth-stage');
    if (stage) stage.replaceChildren();
    window.chrome?.webview?.postMessage?.({
      type: 'ESP_PREVIEW_MESH',
      mesh: 'meshes/actors/character/characterassets/malebody.nif',
      look: this._stealthLook(),
      requestId: this._stealthPreviewRequest
    });
  }

  _mountStealthMesh(data) {
    const stage = document.getElementById('esp-stealth-stage');
    if (!stage) return;
    try { this._stealthViewer?.dispose?.(); } catch {}
    this._stealthViewer = null;
    stage.replaceChildren();
    if (!data?.ok || !data.mesh) {
      stage.insertAdjacentHTML('beforeend', `<div class="esp-preview-empty">${this._escape(data?.error || t('esp_preview_failed', 'Mesh preview unavailable.'))}</div>`);
      return;
    }
    this._stealthViewer = mountMeshViewer(stage, data.mesh, { look: this._stealthLook(), background: [0.34, 0.36, 0.38] });
  }

  _confirmShaderImport() {
    this.openStealthOutline();
  }

  uninstallFlow() {
    this._pendingUninstall = true;
    window.chrome?.webview?.postMessage?.({ type: 'ESP_LIST_INSTALLED' });
  }

  async _showUninstallDialog() {
    const mods = this.installed || [];
    if (!mods.length) {
      await window.appConfirm?.({
        compact: true,
        title: t('esp_uninstall', 'Uninstall'),
        message: t('esp_no_installed', 'No ESP_ mods installed.'),
        okText: t('ok', 'OK')
      });
      return;
    }
    const pick = await window.appPrompt?.({
      compact: true,
      title: t('esp_uninstall', 'Uninstall'),
      promptLabel: t('esp_uninstall_prompt', 'ESP Mod to Remove'),
      choices: mods.map((m) => ({ value: m.key, label: m.name || m.key })),
      defaultValue: mods[0]?.key || '',
      okText: t('uninstall', 'Uninstall'),
      danger: true
    });
    if (!pick) return;
    window.chrome?.webview?.postMessage?.({ type: 'ESP_UNINSTALL', names: [pick] });
  }

  _espFileName() {
    const base = sanitizeModBase(this.buildName || 'MyESP');
    return base.toLowerCase().startsWith('esp_') ? `${base}.ba2` : `ESP_${base}.ba2`;
  }

  _selectVisibleEntries() {
    for (const e of this.entries) {
      this._selectEntry(e.id, true, { category: e.category || this.activeCategory });
    }
    this._patchPicksAndList();
  }

  _clearPicks() {
    this.selected.clear();
    this._patchPicksAndList();
  }

  async _promptEspName({ title, okText, buildAfter = false } = {}) {
    const name = await window.appPrompt?.({
      compact: true,
      title: title || t('esp_mod_name', 'Mod Name'),
      message: t(
        'esp_create_hint',
        'Creates {0} in BA2 Studio. Enable it to add it to your mod list.',
        this._espFileName()
      ),
      promptLabel: t('esp_mod_name', 'Mod Name'),
      defaultValue: this.buildName || 'MyESP',
      okText: okText || t('ok', 'OK'),
      maxLength: 120
    });
    if (!name) return null;
    this.buildName = String(name).trim() || 'MyESP';
    if (buildAfter) this.build();
    return this.buildName;
  }

  async _createEspFlow() {
    if (this.loading) return;
    if (this.selected.size === 0) {
      this._status(
        t('esp_no_picks', 'Pick at least one item first. Tick an entry or a whole category on the left.'),
        'warning'
      );
      return;
    }
    await this._promptEspName({
      title: t('esp_create', 'Create ESP'),
      okText: t('esp_create', 'Create ESP'),
      buildAfter: true
    });
  }

  async _renameEspFlow() {
    const name = await this._promptEspName({
      title: t('esp_rename', 'Rename ESP…'),
      okText: t('save', 'Save'),
      buildAfter: false
    });
    if (name) {
      this._status(t('esp_renamed', 'ESP will be saved as {0}', this._espFileName()), 'success');
    }
  }

  _removeStaleEspActionsMenus(keep) {
    document.querySelectorAll('[id="esp-actions-dropdown"]').forEach((el) => {
      if (el !== keep) el.remove();
    });
  }

  _closeEspActionsMenu() {
    const dropdown = this._espActionsDropdown || document.getElementById('esp-actions-dropdown');
    const trigger = this._espActionsTrigger || document.getElementById('esp-actions');
    const wrap = trigger?.isConnected ? trigger.closest('.mods-actions-menu-wrap') : null;
    if (dropdown) {
      dropdown.hidden = true;
      dropdown.classList.remove('mods-actions-dropdown--fixed');
      dropdown.style.top = '';
      dropdown.style.left = '';
      dropdown.style.maxHeight = '';
      if (wrap && dropdown.parentElement !== wrap) wrap.appendChild(dropdown);
      else if (!wrap && dropdown.parentElement === document.body) dropdown.remove();
    }
    if (trigger) trigger.setAttribute('aria-expanded', 'false');
    this._espActionsMenuIgnoreOutside = false;
  }

  _positionEspActionsMenu(trigger, menu) {
    if (!trigger || !menu) return;
    if (menu.parentElement !== document.body) document.body.appendChild(menu);
    menu.classList.add('mods-actions-dropdown--fixed');
    menu.hidden = false;
    const prevVis = menu.style.visibility;
    menu.style.visibility = 'hidden';
    const maxH = Math.min(window.innerHeight * 0.7, 480);
    menu.style.maxHeight = `${Math.round(maxH)}px`;
    const menuW = menu.offsetWidth || 220;
    const menuH = Math.min(menu.scrollHeight || maxH, maxH);
    menu.style.visibility = prevVis || '';
    const r = trigger.getBoundingClientRect();
    let top = r.bottom + 6;
    let left = r.right - menuW;
    if (top + menuH > window.innerHeight - 8) top = Math.max(8, r.top - menuH - 6);
    if (left < 8) left = 8;
    if (left + menuW > window.innerWidth - 8) left = window.innerWidth - menuW - 8;
    menu.style.top = `${Math.round(top)}px`;
    menu.style.left = `${Math.round(left)}px`;
  }

  _mountEspActionsMenu() {
    const trigger = this.root?.querySelector('#esp-actions');
    const dropdown = this.root?.querySelector('#esp-actions-dropdown');
    if (!trigger || !dropdown) return;
    if (this._espActionsMenuAbort) this._espActionsMenuAbort.abort();
    this._espActionsMenuAbort = new AbortController();
    const { signal } = this._espActionsMenuAbort;
    this._removeStaleEspActionsMenus(dropdown);
    this._espActionsTrigger = trigger;
    this._espActionsDropdown = dropdown;
    this._closeEspActionsMenu();

    trigger.addEventListener('click', (e) => {
      e.preventDefault();
      e.stopPropagation();
      const open = dropdown.hidden;
      if (open) {
        this._espActionsMenuIgnoreOutside = true;
        this._positionEspActionsMenu(trigger, dropdown);
        trigger.setAttribute('aria-expanded', 'true');
        try { window.lucide?.createIcons?.(); } catch {}
        queueMicrotask(() => { this._espActionsMenuIgnoreOutside = false; });
      } else {
        this._closeEspActionsMenu();
      }
    }, { signal });

    document.addEventListener('click', (e) => {
      if (!trigger.isConnected) {
        this._closeEspActionsMenu();
        return;
      }
      if (this._espActionsMenuIgnoreOutside) return;
      const inside = trigger.contains(e.target) || dropdown.contains(e.target);
      if (!inside) this._closeEspActionsMenu();
    }, { signal });

    window.addEventListener('resize', () => this._closeEspActionsMenu(), { signal });
    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') this._closeEspActionsMenu();
    }, { signal });

    const bind = (id, fn) => {
      dropdown.querySelector(`#${id}`)?.addEventListener('click', (e) => {
        e.stopPropagation();
        this._closeEspActionsMenu();
        fn();
      }, { signal });
    };
    bind('esp-action-scan', () => this.scan(true));
    bind('esp-action-refresh', () => this.scan(false));
    bind('esp-action-rename', () => this._renameEspFlow());
    bind('esp-action-import', () => {
      window.chrome?.webview?.postMessage?.({ type: 'ESP_PICK_IMPORT_BA2' });
    });
    bind('esp-action-stealth', () => this.openStealthOutline());
    bind('esp-action-save', () => this.saveProject());
    bind('esp-action-open', () => this.openProject());
    bind('esp-action-select-visible', () => this._selectVisibleEntries());
    bind('esp-action-clear', () => this._clearPicks());
    bind('esp-action-uninstall', () => this.uninstallFlow());
  }

  _closeEspContextMenu() {
    document.querySelectorAll('.esp-row-context-menu').forEach((m) => m.remove());
    if (this._espContextAbort) {
      this._espContextAbort.abort();
      this._espContextAbort = null;
    }
  }

  _mountEspContextMenu() {
    const list = document.getElementById('esp-entry-list');
    const cats = document.getElementById('esp-cat-list');
    if (!list && !cats) return;
    if (this._espContextRootAbort) this._espContextRootAbort.abort();
    this._espContextRootAbort = new AbortController();
    const { signal } = this._espContextRootAbort;

    const openMenu = (e, itemsHtml, onBind) => {
      e.preventDefault();
      e.stopPropagation();
      this._closeEspContextMenu();
      this._espContextAbort = new AbortController();
      const dismissSignal = this._espContextAbort.signal;
      const menu = document.createElement('div');
      menu.className = 'bundle-menu-dropdown file-entry-context-menu esp-row-context-menu';
      menu.innerHTML = itemsHtml;
      document.body.appendChild(menu);
      try { window.lucide?.createIcons?.({ nodes: [menu] }); } catch {}
      onBind?.(menu);

      const pad = 8;
      let left = e.clientX;
      let top = e.clientY;
      const mw = menu.offsetWidth || 220;
      const mh = menu.offsetHeight || 200;
      if (left + mw > window.innerWidth - pad) left = window.innerWidth - mw - pad;
      if (top + mh > window.innerHeight - pad) top = window.innerHeight - mh - pad;
      menu.style.position = 'fixed';
      menu.style.left = `${Math.max(pad, left)}px`;
      menu.style.top = `${Math.max(pad, top)}px`;
      menu.style.zIndex = '10060';

      const closeOnDismiss = (ev) => {
        if (!menu.contains(ev.target)) this._closeEspContextMenu();
      };
      setTimeout(() => {
        document.addEventListener('click', closeOnDismiss, { signal: dismissSignal });
        document.addEventListener('contextmenu', closeOnDismiss, { signal: dismissSignal });
        document.addEventListener('scroll', () => this._closeEspContextMenu(), { signal: dismissSignal, capture: true });
        document.addEventListener('keydown', (ev) => {
          if (ev.key === 'Escape') this._closeEspContextMenu();
        }, { signal: dismissSignal });
      }, 0);
    };

    const bindAction = (menu, action, fn) => {
      menu.querySelector(`[data-action="${action}"]`)?.addEventListener('click', (ev) => {
        ev.stopPropagation();
        this._closeEspContextMenu();
        fn();
      });
    };

    list?.addEventListener('contextmenu', (e) => {
      const row = e.target.closest('[data-entry]');
      if (row && list.contains(row)) {
        if (e.target.closest('input, button, a')) return;
        const id = row.getAttribute('data-entry') || '';
        const category = row.getAttribute('data-category') || this.activeCategory || '';
        const on = this.selected.has(id);
        openMenu(e, `
          <div class="bundle-menu-item" data-action="toggle">
            <i data-lucide="${on ? 'square' : 'check-square'}"></i>
            <span>${on ? t('esp_unpick', 'Unpick') : t('esp_pick', 'Pick')}</span>
          </div>
          <div class="bundle-menu-item" data-action="details">
            <i data-lucide="info"></i>
            <span>${t('esp_show_details', 'Show Details')}</span>
          </div>
          <div class="bundle-menu-item" data-action="edit-marker">
            <i data-lucide="move"></i>
            <span>${t('esp_edit_marker', 'Edit Marker…')}</span>
          </div>
          <div class="bundle-menu-item" data-action="apply-look">
            <i data-lucide="paintbrush"></i>
            <span>${t('esp_apply_look_one', 'Apply Current Look')}</span>
          </div>
          <div class="bundle-menu-divider" role="separator"></div>
          <div class="bundle-menu-item" data-action="select-visible">
            <i data-lucide="check-square"></i>
            <span>${t('esp_select_visible', 'Select Visible')}</span>
          </div>
          <div class="bundle-menu-item" data-action="clear">
            <i data-lucide="x-square"></i>
            <span>${t('esp_clear', 'Clear Picks')}</span>
          </div>
        `, (menu) => {
          bindAction(menu, 'toggle', () => {
            this._selectEntry(id, !on, { category });
            this._patchPicksAndList();
          });
          bindAction(menu, 'details', () => {
            this._loadEntryDetails(id);
            this._patchEntryList();
          });
          bindAction(menu, 'edit-marker', () => {
            this._pendingOpenMarkerEditor = true;
            this._loadEntryDetails(id);
            this._patchEntryList();
            if (this._previewMesh && this.selectedEntryId === id) {
              this._pendingOpenMarkerEditor = false;
              this._openMarkerEditor();
            }
          });
          bindAction(menu, 'apply-look', () => {
            const look = { ...this._activeLook() };
            if (!this.selected.has(id)) this._selectEntry(id, true, { category });
            const sel = this.selected.get(id);
            if (sel) sel.look = look;
            this._status(t('esp_look_applied_one', 'Look applied to pick'), 'success');
            this._patchPicksAndList();
            if (id === this.selectedEntryId) this._syncPreviewLook();
          });
          bindAction(menu, 'select-visible', () => this._selectVisibleEntries());
          bindAction(menu, 'clear', () => this._clearPicks());
        });
        return;
      }
      openMenu(e, `
        <div class="bundle-menu-item" data-action="select-visible">
          <i data-lucide="check-square"></i>
          <span>${t('esp_select_visible', 'Select Visible')}</span>
        </div>
        <div class="bundle-menu-item" data-action="clear">
          <i data-lucide="x-square"></i>
          <span>${t('esp_clear', 'Clear Picks')}</span>
        </div>
      `, (menu) => {
        bindAction(menu, 'select-visible', () => this._selectVisibleEntries());
        bindAction(menu, 'clear', () => this._clearPicks());
      });
    }, { signal });

    cats?.addEventListener('contextmenu', (e) => {
      const row = e.target.closest('[data-cat]');
      if (!row || !cats.contains(row)) return;
      const catId = row.getAttribute('data-cat') || '';
      if (catId === PICKS_VIEW_ID) {
        openMenu(e, `
          <div class="bundle-menu-item" data-action="open">
            <i data-lucide="folder-open"></i>
            <span>${t('esp_open_category', 'Open')}</span>
          </div>
          <div class="bundle-menu-item" data-action="clear">
            <i data-lucide="x-square"></i>
            <span>${t('esp_clear', 'Clear Picks')}</span>
          </div>
        `, (menu) => {
          bindAction(menu, 'open', () => this._openCategory(PICKS_VIEW_ID));
          bindAction(menu, 'clear', () => this._clearPicks());
        });
        return;
      }
      openMenu(e, `
        <div class="bundle-menu-item" data-action="open">
          <i data-lucide="folder-open"></i>
          <span>${t('esp_open_category', 'Open')}</span>
        </div>
        <div class="bundle-menu-item" data-action="pick-all">
          <i data-lucide="check-square"></i>
          <span>${t('esp_pick_category', 'Pick Entire Category')}</span>
        </div>
        <div class="bundle-menu-item" data-action="unpick-all">
          <i data-lucide="square"></i>
          <span>${t('esp_unpick_category', 'Unpick Category')}</span>
        </div>
        <div class="bundle-menu-item" data-action="apply-look-list">
          <i data-lucide="paintbrush"></i>
          <span>${t('esp_apply_look', 'Apply Look to This List')}</span>
        </div>
      `, (menu) => {
        bindAction(menu, 'open', () => this._openCategory(catId));
        bindAction(menu, 'pick-all', () => this._pickEntireCategory(catId));
        bindAction(menu, 'unpick-all', () => this._unpickCategory(catId));
        bindAction(menu, 'apply-look-list', () => {
          const look = this._activeLook();
          const changedCat = this.activeCategory !== catId || this._isSearching();
          this._clearSearchUi();
          this.activeCategory = catId;
          this._patchCategories();
          this._patchListHeader();
          this._applyLookToActiveList(look);
          if (changedCat) this.queryEntries({ reset: true });
        });
      });
    }, { signal });
  }

  _normalizeLook(look) {
    if (!look || typeof look !== 'object') return {};
    const out = {};
    const set = (key, val) => {
      if (val !== undefined) out[key] = val;
    };
    const heightRaw = look.markerHeight ?? look.MarkerHeight;
    const gapRaw = look.markerGap ?? look.MarkerGap;
    set('mode', look.mode ?? look.Mode);
    set('r', look.r ?? look.R);
    set('g', look.g ?? look.G);
    set('b', look.b ?? look.B);
    set('alpha', look.alpha ?? look.Alpha);
    set('strength', look.strength ?? look.Strength);
    set('throughWalls', look.throughWalls ?? look.ThroughWalls);
    set('marker', look.marker ?? look.Marker);
    if (heightRaw != null && heightRaw !== '') out.markerHeight = normalizeMarkerScale(heightRaw);
    if (gapRaw != null && gapRaw !== '') out.markerGap = normalizeMarkerGap(gapRaw);
    const textRaw = look.markerText ?? look.MarkerText;
    if (textRaw !== undefined) out.markerText = sanitizeMarkerText(textRaw ?? '');
    set('markerSpin', look.markerSpin ?? look.MarkerSpin);
    if (look.markerFaceCamera !== undefined || look.MarkerFaceCamera !== undefined) {
      out.markerFaceCamera = !!(look.markerFaceCamera ?? look.MarkerFaceCamera);
    }
    if (look.markerCenter !== undefined || look.MarkerCenter !== undefined) {
      out.markerCenter = !!(look.markerCenter ?? look.MarkerCenter);
    }
    if (look.markerFont !== undefined || look.MarkerFont !== undefined) {
      out.markerFont = normalizeMarkerFont(look.markerFont ?? look.MarkerFont);
    }
    return { ...out, ...normalizeMarkerOffset(look) };
  }

  /** Effective look for any entry (per-pick fields override the editor defaults). */
  _entryLook(entryId) {
    const sel = entryId ? this.selected.get(entryId) : null;
    const base = { ...defaultLook(), ...this.look };
    if (!sel?.look) return base;
    const merged = { ...base, ...sel.look };
    return {
      ...merged,
      r: Number.isFinite(Number(merged.r)) ? Number(merged.r) : base.r,
      g: Number.isFinite(Number(merged.g)) ? Number(merged.g) : base.g,
      b: Number.isFinite(Number(merged.b)) ? Number(merged.b) : base.b,
      markerHeight: Number.isFinite(Number(sel.look.markerHeight))
        ? Number(sel.look.markerHeight)
        : base.markerHeight,
      markerGap: Number.isFinite(Number(sel.look.markerGap))
        ? normalizeMarkerGap(sel.look.markerGap)
        : base.markerGap,
      markerText: sanitizeMarkerText(sel.look.markerText ?? base.markerText),
      ...normalizeMarkerOffset(merged)
    };
  }

  /** Active look for the selected entry (per-pick fields override the editor defaults). */
  _activeLook() {
    return this._entryLook(this.selectedEntryId);
  }

  /**
   * Single write path for look edits: update only the selected pick (leaving the
   * default look for other entries untouched unless explicitly requested), then
   * refresh the list and preview in place.
   */
  _updateLook(patch, opts = {}) {
    if (!patch || typeof patch !== 'object') return;
    const next = { ...patch };
    if (Object.prototype.hasOwnProperty.call(next, 'markerText')) {
      next.markerText = sanitizeMarkerText(next.markerText);
    }
    if (Object.prototype.hasOwnProperty.call(next, 'markerHeight')) {
      next.markerHeight = normalizeMarkerScale(next.markerHeight);
    }
    if (Object.prototype.hasOwnProperty.call(next, 'markerGap')) {
      next.markerGap = normalizeMarkerGap(next.markerGap);
    }
    let addedPick = false;
    if (this.selectedEntryId && !opts.updateDefaultOnly) {
      addedPick = this._writePickLook(next);
    }
    if (opts.updateDefault || !this.selectedEntryId) {
      Object.assign(this.look, next);
      Object.assign(this.look, normalizeMarkerOffset(this.look));
    }
    if (opts.rerenderLook) this._patchLookEditor();
    else if (opts.syncOffsetFields) this._syncOffsetFields();
    if (addedPick && this._isPicksView()) {
      this._patchPicksAndList();
    } else {
      this._patchPicksCount();
      this._patchCategories();
      this._patchEntryList();
    }
    this._syncPreviewLook();
  }

  _writePickLook(patch) {
    const id = this.selectedEntryId;
    if (!id) return false;
    let added = false;
    let sel = this.selected.get(id);
    if (!sel) {
      this._selectEntry(id, true, {});
      sel = this.selected.get(id);
      added = true;
    }
    if (!sel) return false;
    const next = { ...this._entryLook(id), ...patch };
    if (Object.prototype.hasOwnProperty.call(patch, 'markerText')) {
      next.markerText = sanitizeMarkerText(patch.markerText);
    }
    if (Object.prototype.hasOwnProperty.call(patch, 'markerHeight')) {
      next.markerHeight = normalizeMarkerScale(patch.markerHeight);
    }
    if (Object.prototype.hasOwnProperty.call(patch, 'markerGap')) {
      next.markerGap = normalizeMarkerGap(patch.markerGap);
    }
    Object.assign(next, normalizeMarkerOffset(next));
    sel.look = next;
    return added;
  }

  _syncOffsetFields() {
    const off = normalizeMarkerOffset(this._activeLook());
    this.root?.querySelectorAll('[data-marker-off]')?.forEach((el) => {
      const key = el.getAttribute('data-marker-off');
      if (!key || !(key in off)) return;
      if (document.activeElement === el) return;
      el.value = String(off[key]);
    });
  }

  _patchLookEditor() {
    const pane = this.root?.querySelector('.esp-detail-pane');
    if (!pane) return;
    const host = pane.querySelector('.esp-look');
    const html = this._renderLookEditor();
    if (!html) {
      host?.remove();
      return;
    }
    const wrap = document.createElement('div');
    wrap.innerHTML = html;
    const next = wrap.firstElementChild;
    if (!next) return;
    if (host) host.replaceWith(next);
    else pane.appendChild(next);
    this._bindLookEditor();
  }

  _applyProject(project) {
    const req = project.request || project.Request || {};
    this.buildName = req.name || req.Name || project.name || project.Name || 'MyESP';
    this.look = { ...defaultLook(), ...this._normalizeLook(req.defaultLook || req.DefaultLook || {}) };
    this.selected.clear();
    const items = req.items || req.Items || [];
    for (const item of items) {
      const entryId = item.entryId || item.EntryId;
      if (!entryId) continue;
      const partIds = item.partIds || item.PartIds;
      const category = item.category || item.Category || this.entryMap.get(entryId)?.category || '';
      this.selected.set(entryId, {
        partIds: partIds ? new Set(partIds) : null,
        look: item.look || item.Look ? this._normalizeLook(item.look || item.Look) : null,
        category
      });
    }
    this._rerender();
    this._status(t('esp_project_loaded', 'Project loaded ({0} picks)', this.selected.size), 'success');
  }

  _selectEntry(id, on, meta = {}) {
    if (!on) {
      this.selected.delete(id);
      return;
    }
    const fromEntry = this.entryMap.get(id);
    const fallbackCat = this._isPicksView() ? '' : (this.activeCategory || '');
    const category = meta.category || fromEntry?.category || fallbackCat;
    const existing = this.selected.get(id);
    if (!existing) {
      this.selected.set(id, { partIds: null, look: null, category });
      return;
    }
    if (category && !existing.category) existing.category = category;
  }

  _pickCategory(sel, id) {
    return sel?.category
      || this.entryMap.get(id)?.category
      || '';
  }

  _applyLookToActiveList(sourceLook = null) {
    const src = {
      ...defaultLook(),
      ...this.look,
      ...(sourceLook ? this._normalizeLook(sourceLook) : this._activeLook())
    };
    const searching = this._isSearching();
    const visibleIds = searching ? new Set(this.entries.map((e) => e.id)) : null;
    const cat = this.activeCategory || '';
    const applyAll = !searching && (!cat || cat === PICKS_VIEW_ID);
    let n = 0;
    for (const [id, sel] of this.selected.entries()) {
      if (searching) {
        if (!visibleIds.has(id)) continue;
      } else {
        const pickCat = this._pickCategory(sel, id);
        if (!applyAll && pickCat !== cat) continue;
      }
      // Keep each pick's height and letter text; copy shared look fields only.
      const prev = sel.look || {};
      sel.look = {
        ...src,
        markerHeight: Number.isFinite(Number(prev.markerHeight))
          ? Number(prev.markerHeight)
          : src.markerHeight,
        markerText: sanitizeMarkerText(
          prev.markerText != null && prev.markerText !== ''
            ? prev.markerText
            : src.markerText
        )
      };
      if (!sel.category && !applyAll && !searching && cat) sel.category = cat;
      n += 1;
    }
    this._patchPicksCount();
    this._patchCategories();
    this._patchEntryList();
    this._syncPreviewLook();
    this._status(t('esp_look_applied', 'Look applied to {0} picks in this list', n), 'success');
  }

  _loadEntryDetails(id) {
    this.selectedEntryId = id;
    const cached = this._detailCache.get(id);
    if (cached) {
      this.detailEntry = cached;
      this._patchDetails();
      this._bindParts();
      this._requestPreviewMesh(cached);
      return;
    }
    this._previewMesh = null;
    this._previewError = '';
    this._patchDetails();
    window.chrome?.webview?.postMessage?.({ type: 'ESP_ENTRY', id });
  }

  _categoryLabel(id) {
    if (!id) return '';
    if (id === PICKS_VIEW_ID) return t('esp_your_picks', 'Your Picks');
    if (id.startsWith('component:')) {
      return t('esp_cat_junk_component', 'Junk: {0}', id.slice('component:'.length));
    }
    const mapped = CATEGORY_LABELS[id];
    if (mapped) return t(mapped[0], mapped[1]);
    const c = this.categories.find((x) => catId(x) === id);
    return c ? (c.label ?? c.Label ?? id) : id;
  }

  _recordTypeLabel(code) {
    const mapped = RECORD_TYPE_LABELS[code];
    if (mapped) return t(mapped[0], mapped[1]);
    return code || '';
  }

  _renderCategories() {
    if (!this.categories.length) {
      return `<div class="esp-empty">${t('esp_no_catalog', 'Scan the game to build the catalog.')}</div>`;
    }
    const searching = this._isSearching();
    const picksActive = !searching && this._isPicksView();
    const picksRow = `
      <div class="esp-cat esp-cat--picks ${picksActive ? 'active' : ''}" data-cat="${PICKS_VIEW_ID}">
        <button type="button" class="esp-cat-open" data-cat-open="${PICKS_VIEW_ID}">
          <span>${this._escape(t('esp_your_picks', 'Your Picks'))}</span>
          <span class="esp-cat-count">${this.selected.size}</span>
        </button>
      </div>`;
    const rows = this.categories.map((c) => {
      const id = catId(c);
      const label = this._categoryLabel(id) || t('esp_unnamed', 'Unnamed');
      const total = catCount(c);
      const picked = this._categoryPickedCount(id);
      const active = !searching && !this._isPicksView() && id === this.activeCategory;
      const countLabel = picked > 0 ? `${picked} / ${total}` : String(total);
      return `
      <div class="esp-cat ${active ? 'active' : ''}" data-cat="${this._escape(id)}">
        <input type="checkbox" class="mod-select esp-cat-check" data-cat-toggle="${this._escape(id)}" ${picked > 0 && picked >= total ? 'checked' : ''} aria-label="${this._escape(t('esp_pick_category', 'Pick Entire Category'))}" />
        <button type="button" class="esp-cat-open" data-cat-open="${this._escape(id)}">
          <span>${this._escape(label)}</span>
          <span class="esp-cat-count">${this._escape(countLabel)}</span>
        </button>
      </div>`;
    }).join('');
    return picksRow + rows;
  }

  _renderEntries() {
    if (!this.entries.length) {
      return `<div class="esp-empty">${this.querying || this.loading ? t('esp_scanning', 'Scanning...') : t('esp_no_entries', 'No Entries')}</div>`;
    }
    const showCategory = this._isSearching() || this._isPicksView();
    return this.entries.map((e) => {
      const on = this.selected.has(e.id);
      const active = e.id === this.selectedEntryId;
      const shared = e.shared || (e.sharesMeshWith?.length > 0);
      const typeLabel = this._recordTypeLabel(e.recordType || '');
      const metaBits = [typeLabel];
      if (showCategory) {
        const catLabel = this._categoryLabel(e.category || '');
        if (catLabel) metaBits.push(catLabel);
      }
      if (shared) metaBits.push(t('esp_shares_mesh', 'Shares Mesh'));
      const look = on ? this._entryLook(e.id) : null;
      const swatchHex = look ? this._toHex(look.r, look.g, look.b) : '';
      return `
        <div class="esp-entry ${on ? 'selected' : ''} ${active ? 'active' : ''}" data-entry="${this._escape(e.id)}" data-category="${this._escape(e.category || '')}">
          <input type="checkbox" class="mod-select esp-entry-check" data-toggle="1" ${on ? 'checked' : ''} aria-label="toggle" onclick="event.stopPropagation();" />
          <div class="esp-entry-body">
            <div class="esp-entry-name">${this._escape(e.name || e.editorId || e.id)}</div>
            <div class="esp-entry-meta">${metaBits.map((b) => this._escape(b)).join(' · ')}</div>
          </div>
          ${swatchHex ? `<span class="esp-entry-dot" style="--swatch:${this._escape(swatchHex)}" title="${this._escape(swatchHex)}"></span>` : ''}
        </div>
      `;
    }).join('') + (this.hasMore ? `<div class="esp-empty" id="esp-load-more">${t('esp_loading_more', 'Scroll for more...')}</div>` : '');
  }

  _renderDetails() {
    const e = this.detailEntry && this.detailEntry.id === this.selectedEntryId
      ? this.detailEntry
      : this.entryMap.get(this.selectedEntryId);
    if (!e || e.id !== this.selectedEntryId) {
      return `<div class="esp-empty" id="esp-details-host">${t('esp_pick_entry', 'Select an entry for details.')}</div>`;
    }
    const shares = (e.shareNames || e.sharesMeshWith || []).slice(0, 8);
    const typeLabel = this._recordTypeLabel(e.recordType || '');
    const catLabel = this._categoryLabel(e.category || '');
    return `
      <div class="esp-details" id="esp-details-host">
        <h3>${this._escape(e.name)}</h3>
        <div class="esp-entry-meta">${this._escape(e.editorId || '')} · ${this._escape(typeLabel)} · ${this._escape(catLabel)}</div>
        ${e.components?.length ? `<div class="esp-comps">${t('esp_scraps_to', 'Scraps to')}: ${e.components.map((c) => this._escape(c)).join(', ')}</div>` : ''}
        ${shares.length ? `<div class="esp-shares">${t('esp_shares', 'Also Lights Up')}: ${shares.map((s) => this._escape(s)).join(', ')}</div>` : ''}
        <div class="esp-preview-stage" id="esp-mesh-stage" aria-label="${this._escape(t('esp_preview', 'Look Preview'))}">
          ${this._previewError ? `<div class="esp-preview-empty">${this._escape(this._previewError)}</div>` : (!this._previewMesh ? `<div class="esp-preview-empty">${this._escape(t('esp_preview_loading', 'Loading mesh...'))}</div>` : '')}
        </div>
        <div class="esp-parts" id="esp-parts">
          ${(e.parts || []).map((p) => {
            const sel = this.selected.get(e.id);
            const checked = !sel?.partIds || sel.partIds.has(p.id);
            return `<label class="esp-part"><input type="checkbox" class="mod-select" data-part="${this._escape(p.id)}" ${checked ? 'checked' : ''}/> <span>${this._escape(p.label)}${p.shared ? ` (${t('esp_shared', 'Shared')})` : ''}</span><div class="esp-part-mesh">${this._escape(p.mesh)}</div></label>`;
          }).join('') || `<div class="esp-empty">${t('esp_no_parts', 'No Mesh Parts')}</div>`}
        </div>
      </div>
    `;
  }

  _renderLookEditor() {
    const e = this.detailEntry && this.detailEntry.id === this.selectedEntryId
      ? this.detailEntry
      : this.entryMap.get(this.selectedEntryId);
    if (!e || e.id !== this.selectedEntryId) return '';
    return `
      <div class="esp-look">
        <button type="button" class="btn primary esp-open-editor" id="esp-open-editor">${t('esp_open_editor', 'Open Editor')}</button>
      </div>
    `;
  }

  _bindEntryRows() {
    this.root?.querySelectorAll('[data-entry]').forEach((row) => {
      row.addEventListener('click', (ev) => {
        const id = row.getAttribute('data-entry');
        const category = row.getAttribute('data-category') || this.activeCategory || '';
        if (ev.target.closest('[data-toggle]')) {
          const check = row.querySelector('[data-toggle]');
          const on = check?.checked ?? !this.selected.has(id);
          this._selectEntry(id, on, { category });
          this._patchPicksAndList();
          return;
        }
        this._loadEntryDetails(id);
        this._patchEntryList();
      });
      row.querySelector('[data-toggle]')?.addEventListener('change', (ev) => {
        const id = row.getAttribute('data-entry');
        const category = row.getAttribute('data-category') || this.activeCategory || '';
        this._selectEntry(id, !!ev.target.checked, { category });
        this._patchPicksAndList();
      });
    });
  }

  _bindScroll() {
    const list = this.root?.querySelector('#esp-entry-list');
    if (!list) return;
    list.addEventListener('scroll', () => {
      if (!this.hasMore || this.querying) return;
      if (list.scrollTop + list.clientHeight >= list.scrollHeight - 80) {
        this.queryEntries({ append: true });
      }
    });
  }

  _setRangeFill(el) {
    if (!el) return;
    const pct = rangePercent(el.min, el.max, el.value);
    el.style.setProperty('--value', pct + '%');
  }

  _bindLookEditor() {
    this.root.querySelector('#esp-open-editor')?.addEventListener('click', () => this._openMarkerEditor());
  }

  _requestPreviewMesh(entry) {
    // Prefer a marker-host part (head/torso) when present.
    const parts = entry?.parts || [];
    let mesh = '';
    for (const p of parts) {
      const m = (p.mesh || p.Mesh || '').replace(/\\/g, '/').toLowerCase();
      if (/\/parts\/head|\/parts\/torso/.test(m) || /(^|\/)head[^/]*\.nif$|(^|\/)torso[^/]*\.nif$/.test(m)) {
        mesh = p.mesh || p.Mesh || '';
        break;
      }
    }
    if (!mesh) mesh = parts[0]?.mesh || parts[0]?.Mesh || '';
    if (!mesh) {
      this._previewMesh = null;
      this._previewMeshPath = '';
      this._previewError = t('esp_no_parts', 'No Mesh Parts');
      this._disposePreview();
      this._patchPreviewStage();
      return;
    }
    const entryId = entry?.id || entry?.Id || this.selectedEntryId || '';
    const cacheKey = `${entryId}|${mesh.toLowerCase()}`;
    this._previewMeshPath = mesh;
    this._previewRequestKey = cacheKey;
    const cachedMesh = this._previewCache.get(cacheKey);
    if (cachedMesh) {
      this._previewError = '';
      this._previewMesh = cachedMesh;
      this._previewRequest += 1;
      this._mountPreview();
      if (this._pendingOpenMarkerEditor) {
        this._pendingOpenMarkerEditor = false;
        this._openMarkerEditor();
      }
      return;
    }
    this._previewMesh = null;
    this._previewError = '';
    this._disposePreview();
    this._patchPreviewStage();
    this._previewRequest += 1;
    const look = this._activeLook();
    window.chrome?.webview?.postMessage?.({
      type: 'ESP_PREVIEW_MESH',
      mesh,
      entryId,
      look,
      requestId: this._previewRequest
    });
  }

  _disposePreview() {
    this._closeMarkerEditor({ discard: true, silent: true });
    try { this._meshViewer?.dispose?.(); } catch {}
    this._meshViewer = null;
  }

  _editorTitle() {
    const e = this.detailEntry && this.detailEntry.id === this.selectedEntryId
      ? this.detailEntry
      : this.entryMap.get(this.selectedEntryId);
    return e?.name || t('esp_marker_editor', 'Marker Editor');
  }

  _edSection(id, title, body, { open = true, hidden = false } = {}) {
    return `
      <details class="esp-ed-section" id="${id}" ${open ? 'open' : ''} ${hidden ? 'hidden' : ''}>
        <summary class="esp-ed-section-summary">${this._escape(title)}</summary>
        <div class="esp-ed-section-body">${body}</div>
      </details>
    `;
  }

  _edRange(id, label, min, max, step, value, fmt = 'raw') {
    const pct = rangePercent(min, max, value);
    const kind = fmt === 'pct' || fmt === '1' ? fmt : 'raw';
    let shown = String(value);
    if (kind === 'pct') shown = `${Math.round(Number(value) * 100)}%`;
    else if (kind === '1') shown = Number(value).toFixed(1);
    else shown = String(Math.round(Number(value) * 100) / 100);
    return `
      <label class="esp-ed-field esp-ed-field--range">
        <span class="esp-ed-label">${this._escape(label)}</span>
        <div class="esp-ed-range-row">
          <input type="range" id="${id}" class="tweak-range" min="${min}" max="${max}" step="${step}" value="${value}" style="--value: ${pct}%;" data-ed-fmt="${kind}" />
          <span class="esp-ed-value" data-ed-value-for="${id}">${this._escape(shown)}</span>
        </div>
      </label>
    `;
  }

  _edSwitch(id, label, checked, disabled = false) {
    return `
      <div class="esp-ed-field esp-ed-field--switch">
        <span class="esp-ed-label">${this._escape(label)}</span>
        <label class="switch">
          <input type="checkbox" id="${id}" ${checked ? 'checked' : ''} ${disabled ? 'disabled' : ''}/>
          <span class="slider"></span>
        </label>
      </div>
    `;
  }

  _edNum(key, label, value, step = 1) {
    const v = Number.isFinite(Number(value)) ? Number(value) : 0;
    return `
      <label class="esp-ed-num">
        <span>${this._escape(label)}</span>
        <input type="number" class="theme-creator-color-text" data-ed-num="${key}" step="${step}" value="${v}" />
      </label>
    `;
  }

  _formatEdValue(el) {
    const v = Number(el.value);
    const fmt = el.getAttribute('data-ed-fmt') || 'raw';
    if (fmt === 'pct') return `${Math.round(v * 100)}%`;
    if (fmt === '1') return Number.isFinite(v) ? v.toFixed(1) : '0.0';
    return Number.isFinite(v) ? String(Math.round(v * 100) / 100) : '0';
  }

  _openMarkerEditor() {
    if (!this._previewMesh) {
      this._status(t('esp_preview_loading', 'Loading mesh...'), 'info');
      return;
    }
    if (this._editorEl) return;
    this._draftLook = { ...this._activeLook() };
    this._editorTool = 'move';
    const overlay = document.createElement('div');
    overlay.className = 'esp-editor-overlay';
    overlay.innerHTML = this._renderMarkerEditor(this._draftLook);
    document.body.appendChild(overlay);
    this._editorEl = overlay;

    const stage = overlay.querySelector('#esp-editor-stage');
    this._editorViewer = mountMeshViewer(stage, this._previewMesh, {
      look: this._draftLook,
      onMarkerEdit: (delta) => this._applyDraftDelta(delta)
    });
    this._editorViewer?.setTool?.(this._editorTool);
    this._bindMarkerEditor(overlay);

    this._editorKeyHandler = (e) => {
      if (e.key !== 'Escape') return;
      e.preventDefault();
      const active = document.activeElement;
      if (active && overlay.contains(active) && (
        active.matches('input, select, textarea') || active.isContentEditable
      )) {
        active.blur();
        return;
      }
      this._closeMarkerEditor({ discard: true });
    };
    window.addEventListener('keydown', this._editorKeyHandler);
  }

  _renderMarkerEditor(look) {
    const l = look || defaultLook();
    const hex = this._toHex(l.r, l.g, l.b);
    const sizeVal = normalizeMarkerScale(l.markerHeight);
    const heightVal = normalizeMarkerGap(l.markerGap);
    const letterText = sanitizeMarkerText(l.markerText || '');
    const tool = this._editorTool || 'move';
    const title = this._editorTitle();
    const off = normalizeMarkerOffset(l);
    const isLetter = l.marker === 'letter';
    const showMarker = l.marker !== 'none';

    const lookBody = `
      <div class="esp-look-modes esp-editor-modes">
        ${LOOK_MODES.map((m) => `
          <button type="button" class="esp-mode ${l.mode === m.id ? 'active' : ''}" data-ed-mode="${m.id}">${t(m.key, m.label)}</button>
        `).join('')}
      </div>
      <div class="esp-ed-field">
        <span class="esp-ed-label">${t('esp_color', 'Color')}</span>
        <div class="esp-color-row">
          <input type="color" id="esp-ed-color" class="theme-creator-color-swatch" value="${hex}" />
          <input type="text" id="esp-ed-color-text" class="theme-creator-color-text" value="${hex}" spellcheck="false" />
        </div>
      </div>
      ${this._edRange('esp-ed-alpha', t('esp_alpha', 'Opacity'), 0.1, 1, 0.05, l.alpha, 'pct')}
      ${this._edRange('esp-ed-strength', t('esp_strength', 'Strength'), 0.3, 6, 0.1, l.strength, '1')}
      ${this._edSwitch('esp-ed-walls', t('esp_through_walls', 'Through Walls'), !!(l.throughWalls && l.mode !== 'bright'), l.mode === 'bright')}
    `;

    const markerBody = `
      <label class="esp-ed-field">
        <span class="esp-ed-label">${t('esp_marker', 'Marker')}</span>
        <select id="esp-ed-marker" class="tweak-select">
          ${MARKERS.map((m) => `<option value="${m.id}" ${l.marker === m.id ? 'selected' : ''}>${t(m.key, m.label)}</option>`).join('')}
        </select>
      </label>
      <div id="esp-ed-marker-controls" ${showMarker ? '' : 'hidden'}>
        ${this._edRange('esp-ed-size', t('esp_marker_size', 'Size'), MARKER_SCALE_MIN, MARKER_SCALE_MAX, 0.1, sizeVal, '1')}
        ${this._edRange('esp-ed-height', t('esp_marker_height', 'Height'), MARKER_GAP_MIN, MARKER_GAP_MAX, 1, heightVal, 'raw')}
        ${this._edSwitch('esp-ed-spin', t('esp_marker_spin', 'Spin Marker'), l.markerSpin !== false && !l.markerFaceCamera, !!l.markerFaceCamera)}
      </div>
    `;

    const lettersBody = `
      <label class="esp-ed-field">
        <span class="esp-ed-label">${t('esp_marker_text', 'Letters')}</span>
        <input type="text" id="esp-ed-letter" class="theme-creator-color-text" maxlength="16" spellcheck="false" value="${this._escape(letterText)}" />
      </label>
      <label class="esp-ed-field">
        <span class="esp-ed-label">${t('esp_marker_font', 'Font')}</span>
        <select id="esp-ed-font" class="tweak-select">
          ${MARKER_FONTS.map((f) => `<option value="${f.id}" ${normalizeMarkerFont(l.markerFont) === f.id ? 'selected' : ''}>${t(f.key, f.label)}</option>`).join('')}
        </select>
      </label>
      ${this._edSwitch('esp-ed-face-camera', t('esp_marker_face_camera', 'Face Player'), !!l.markerFaceCamera)}
    `;

    const placeBody = `
      <div class="esp-ed-num-grid">
        ${this._edNum('markerOffsetX', 'X', off.markerOffsetX, 0.1)}
        ${this._edNum('markerOffsetY', 'Y', off.markerOffsetY, 0.1)}
        ${this._edNum('markerOffsetZ', 'Z', off.markerOffsetZ, 0.1)}
      </div>
      <div class="esp-ed-num-grid">
        ${this._edNum('markerRotPitch', t('esp_rot_pitch', 'Pitch'), off.markerRotPitch, 1)}
        ${this._edNum('markerRotRoll', t('esp_rot_roll', 'Roll'), off.markerRotRoll, 1)}
        ${this._edNum('markerRotYaw', t('esp_rot_yaw', 'Yaw'), off.markerRotYaw, 1)}
      </div>
      <div class="esp-ed-btn-row">
        <button type="button" class="btn btn-secondary" id="esp-ed-center" ${isLetter ? '' : 'hidden'}>${t('esp_marker_center', 'Center on Item')}</button>
        <button type="button" class="btn btn-secondary" id="esp-ed-reset">${t('esp_reset_position', 'Reset Position')}</button>
      </div>
    `;

    return `
      <div class="esp-editor-backdrop" data-esp-editor-dismiss="1"></div>
      <div class="esp-editor-panel" role="dialog" aria-label="${this._escape(title)}">
        <header class="esp-ed-header">
          <h3 class="esp-ed-title">${this._escape(title)}</h3>
          <button type="button" class="btn btn-secondary esp-ed-close" id="esp-ed-close" title="${this._escape(t('close', 'Close'))}" aria-label="${this._escape(t('close', 'Close'))}"><span aria-hidden="true">×</span></button>
        </header>
        <div class="esp-ed-body">
          <div class="esp-ed-viewport">
            <div class="esp-ed-floating">
              <div class="esp-editor-tools">
                <button type="button" class="btn btn-secondary esp-ed-tool ${tool === 'move' ? 'active' : ''}" data-ed-tool="move">${t('esp_tool_move', 'Move')}</button>
                <button type="button" class="btn btn-secondary esp-ed-tool ${tool === 'updown' ? 'active' : ''}" data-ed-tool="updown">${t('esp_tool_updown', 'Up/Down')}</button>
                <button type="button" class="btn btn-secondary esp-ed-tool ${tool === 'rotate' ? 'active' : ''}" data-ed-tool="rotate">${t('esp_tool_rotate', 'Rotate')}</button>
              </div>
              <button type="button" class="btn btn-secondary" id="esp-ed-reset-view">${t('esp_reset_view', 'Reset View')}</button>
            </div>
            <div class="esp-editor-stage" id="esp-editor-stage"></div>
            <div class="esp-editor-hint">${t('esp_editor_hint', 'Move: drag anywhere (Shift = flat). Up/Down: height. Rotate: drag (Shift = roll). Drag empty space to orbit.')}</div>
          </div>
          <aside class="esp-ed-inspector">
            <div class="esp-ed-inspector-scroll">
              ${this._edSection('esp-ed-sec-look', t('esp_look', 'Look'), lookBody)}
              ${this._edSection('esp-ed-sec-marker', t('esp_marker', 'Marker'), markerBody)}
              ${this._edSection('esp-ed-sec-letters', t('esp_letters', 'Letters'), lettersBody, { hidden: !isLetter })}
              ${this._edSection('esp-ed-sec-place', t('esp_placement', 'Placement'), placeBody, { hidden: !showMarker })}
            </div>
            <div class="esp-ed-footer">
              <button type="button" class="btn btn-secondary" id="esp-ed-apply-list">${t('esp_apply_look', 'Apply Look to This List')}</button>
              <div class="esp-ed-footer-actions">
                <button type="button" class="btn btn-secondary" id="esp-ed-cancel">${t('cancel', 'Cancel')}</button>
                <button type="button" class="btn primary" id="esp-ed-save">${t('save', 'Save')}</button>
              </div>
            </div>
          </aside>
        </div>
      </div>
    `;
  }

  _bindMarkerEditor(overlay) {
    const patchDraft = (patch, opts = {}) => {
      if (!this._draftLook) return;
      Object.assign(this._draftLook, patch);
      if (Object.prototype.hasOwnProperty.call(patch, 'markerText')) {
        this._draftLook.markerText = sanitizeMarkerText(patch.markerText);
      }
      if (Object.prototype.hasOwnProperty.call(patch, 'markerHeight')) {
        this._draftLook.markerHeight = normalizeMarkerScale(patch.markerHeight);
      }
      if (Object.prototype.hasOwnProperty.call(patch, 'markerGap')) {
        this._draftLook.markerGap = normalizeMarkerGap(patch.markerGap);
      }
      Object.assign(this._draftLook, normalizeMarkerOffset(this._draftLook));
      this._editorViewer?.setLook?.(this._draftLook);
      if (opts.syncFields) this._syncEditorFields();
      if (opts.refreshLetter) {
        const isLetter = this._draftLook.marker === 'letter';
        const showMarker = this._draftLook.marker !== 'none';
        const letters = overlay.querySelector('#esp-ed-sec-letters');
        if (letters) letters.hidden = !isLetter;
        const place = overlay.querySelector('#esp-ed-sec-place');
        if (place) place.hidden = !showMarker;
        const markerControls = overlay.querySelector('#esp-ed-marker-controls');
        if (markerControls) markerControls.hidden = !showMarker;
        const centerBtn = overlay.querySelector('#esp-ed-center');
        if (centerBtn) centerBtn.hidden = !isLetter;
      }
      if (opts.syncFaceSpin) {
        const face = overlay.querySelector('#esp-ed-face-camera');
        const spin = overlay.querySelector('#esp-ed-spin');
        if (face) face.checked = !!this._draftLook.markerFaceCamera;
        if (spin) {
          spin.disabled = !!this._draftLook.markerFaceCamera;
          spin.checked = this._draftLook.markerSpin !== false && !this._draftLook.markerFaceCamera;
        }
      }
    };

    overlay.querySelectorAll('[data-ed-mode]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const mode = btn.getAttribute('data-ed-mode');
        const patch = { mode };
        if (mode === 'bright') patch.throughWalls = false;
        patchDraft(patch);
        overlay.querySelectorAll('[data-ed-mode]').forEach((b) => {
          b.classList.toggle('active', b.getAttribute('data-ed-mode') === mode);
        });
        const walls = overlay.querySelector('#esp-ed-walls');
        if (walls) {
          walls.disabled = mode === 'bright';
          if (mode === 'bright') walls.checked = false;
          else walls.checked = !!this._draftLook.throughWalls;
        }
      });
    });

    const applyColor = (hex) => {
      const { r, g, b } = this._fromHex(hex);
      const norm = this._toHex(r, g, b);
      const color = overlay.querySelector('#esp-ed-color');
      const text = overlay.querySelector('#esp-ed-color-text');
      if (color) color.value = norm;
      if (text && document.activeElement !== text) text.value = norm;
      patchDraft({ r, g, b });
    };
    overlay.querySelector('#esp-ed-color')?.addEventListener('input', (e) => applyColor(e.target.value));
    overlay.querySelector('#esp-ed-color-text')?.addEventListener('change', (e) => {
      const v = String(e.target.value || '').trim();
      if (/^#[0-9a-fA-F]{6}$/.test(v)) applyColor(v);
      else if (this._draftLook) e.target.value = this._toHex(this._draftLook.r, this._draftLook.g, this._draftLook.b);
    });

    const bindRange = (sel, key, normalize) => {
      overlay.querySelector(sel)?.addEventListener('input', (e) => {
        this._setRangeFill(e.target);
        const readout = overlay.querySelector(`[data-ed-value-for="${e.target.id}"]`);
        if (readout) readout.textContent = this._formatEdValue(e.target);
        const val = normalize ? normalize(e.target.value) : Number(e.target.value);
        patchDraft({ [key]: val });
      });
    };
    bindRange('#esp-ed-alpha', 'alpha');
    bindRange('#esp-ed-strength', 'strength');
    bindRange('#esp-ed-size', 'markerHeight', normalizeMarkerScale);
    bindRange('#esp-ed-height', 'markerGap', normalizeMarkerGap);

    overlay.querySelector('#esp-ed-walls')?.addEventListener('change', (e) => {
      patchDraft({ throughWalls: !!e.target.checked });
    });
    overlay.querySelector('#esp-ed-marker')?.addEventListener('change', (e) => {
      patchDraft({ marker: e.target.value }, { refreshLetter: true });
    });
    overlay.querySelector('#esp-ed-letter')?.addEventListener('input', (e) => {
      const markerText = sanitizeMarkerText(e.target.value);
      if (e.target.value !== markerText) e.target.value = markerText;
      patchDraft({ markerText });
    });
    overlay.querySelector('#esp-ed-font')?.addEventListener('change', (e) => {
      patchDraft({ markerFont: normalizeMarkerFont(e.target.value) });
    });
    overlay.querySelector('#esp-ed-face-camera')?.addEventListener('change', (e) => {
      const on = !!e.target.checked;
      patchDraft(
        on ? { markerFaceCamera: true, markerSpin: false } : { markerFaceCamera: false },
        { syncFaceSpin: true }
      );
    });
    overlay.querySelector('#esp-ed-center')?.addEventListener('click', () => {
      patchDraft({ markerOffsetX: 0, markerOffsetY: 0 }, { syncFields: true });
    });
    overlay.querySelector('#esp-ed-spin')?.addEventListener('change', (e) => {
      const on = !!e.target.checked;
      patchDraft(
        on ? { markerSpin: true, markerFaceCamera: false } : { markerSpin: false },
        { syncFaceSpin: true }
      );
    });

    overlay.querySelectorAll('[data-ed-num]').forEach((el) => {
      const apply = () => {
        const key = el.getAttribute('data-ed-num');
        if (!key) return;
        let n = Number(el.value);
        if (!Number.isFinite(n)) n = 0;
        if (key.startsWith('markerRot')) n = wrapDegrees(n);
        patchDraft({ [key]: n });
        el.value = String(this._draftLook?.[key] ?? n);
      };
      el.addEventListener('change', apply);
      el.addEventListener('keydown', (e) => {
        if (e.key === 'Enter') {
          e.preventDefault();
          apply();
          el.blur();
        }
      });
    });

    overlay.querySelectorAll('[data-ed-tool]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const tool = btn.getAttribute('data-ed-tool') || 'move';
        this._editorTool = tool;
        this._editorViewer?.setTool?.(tool);
        overlay.querySelectorAll('[data-ed-tool]').forEach((b) => {
          b.classList.toggle('active', b.getAttribute('data-ed-tool') === tool);
        });
      });
    });
    overlay.querySelector('#esp-ed-reset-view')?.addEventListener('click', () => {
      this._editorViewer?.reset?.();
    });
    overlay.querySelector('#esp-ed-reset')?.addEventListener('click', () => {
      patchDraft({
        markerOffsetX: 0, markerOffsetY: 0, markerOffsetZ: 0,
        markerRotPitch: 0, markerRotRoll: 0, markerRotYaw: 0,
        markerGap: MARKER_GAP_DEFAULT,
        markerCenter: false
      }, { syncFields: true });
    });
    overlay.querySelector('#esp-ed-apply-list')?.addEventListener('click', () => {
      if (!this._draftLook) return;
      const draft = { ...this._draftLook };
      this._updateLook(draft, { rerenderLook: true });
      this._applyLookToActiveList(draft);
    });
    overlay.querySelector('#esp-ed-close')?.addEventListener('click', () => {
      this._closeMarkerEditor({ discard: true });
    });
    overlay.querySelector('#esp-ed-cancel')?.addEventListener('click', () => {
      this._closeMarkerEditor({ discard: true });
    });
    overlay.querySelector('#esp-ed-save')?.addEventListener('click', () => {
      this._closeMarkerEditor({ discard: false });
    });
    overlay.querySelector('[data-esp-editor-dismiss]')?.addEventListener('click', () => {
      this._closeMarkerEditor({ discard: true });
    });
  }

  _applyDraftDelta(delta) {
    if (!this._draftLook || !delta) return;
    const d = this._draftLook;
    if (delta.markerOffsetXDelta) {
      d.markerOffsetX = (Number(d.markerOffsetX) || 0) + delta.markerOffsetXDelta;
    }
    if (delta.markerOffsetYDelta) {
      d.markerOffsetY = (Number(d.markerOffsetY) || 0) + delta.markerOffsetYDelta;
    }
    if (delta.markerOffsetZDelta) {
      d.markerOffsetZ = (Number(d.markerOffsetZ) || 0) + delta.markerOffsetZDelta;
    }
    if (delta.markerGapDelta) {
      let gapDelta = delta.markerGapDelta;
      let oz = Number(d.markerOffsetZ) || 0;
      // Raising height first fills any negative Z overflow from dragging below the top.
      if (gapDelta > 0 && oz < 0) {
        const absorb = Math.min(gapDelta, -oz);
        oz += absorb;
        gapDelta -= absorb;
        d.markerOffsetZ = oz;
      }
      const nextGap = (Number(d.markerGap) || 0) + gapDelta;
      if (nextGap < 0) {
        d.markerGap = 0;
        d.markerOffsetZ = (Number(d.markerOffsetZ) || 0) + nextGap;
      } else {
        d.markerGap = normalizeMarkerGap(nextGap);
      }
    }
    if (delta.markerRotYawDelta) {
      d.markerRotYaw = wrapDegrees((Number(d.markerRotYaw) || 0) + delta.markerRotYawDelta);
    }
    if (delta.markerRotPitchDelta) {
      d.markerRotPitch = wrapDegrees((Number(d.markerRotPitch) || 0) + delta.markerRotPitchDelta);
    }
    if (delta.markerRotRollDelta) {
      d.markerRotRoll = wrapDegrees((Number(d.markerRotRoll) || 0) + delta.markerRotRollDelta);
    }
    Object.assign(d, normalizeMarkerOffset(d));
    this._editorViewer?.setLook?.(d);
    this._syncEditorFields();
  }

  _syncEditorFields() {
    const overlay = this._editorEl;
    const look = this._draftLook;
    if (!overlay || !look) return;

    const syncRange = (id, value) => {
      const el = overlay.querySelector(`#${id}`);
      if (!el || document.activeElement === el) return;
      el.value = String(value);
      this._setRangeFill(el);
      const readout = overlay.querySelector(`[data-ed-value-for="${id}"]`);
      if (readout) readout.textContent = this._formatEdValue(el);
    };
    syncRange('esp-ed-alpha', look.alpha);
    syncRange('esp-ed-strength', look.strength);
    syncRange('esp-ed-size', normalizeMarkerScale(look.markerHeight));
    syncRange('esp-ed-height', normalizeMarkerGap(look.markerGap));

    const off = normalizeMarkerOffset(look);
    overlay.querySelectorAll('[data-ed-num]').forEach((el) => {
      if (document.activeElement === el) return;
      const key = el.getAttribute('data-ed-num');
      if (!key || !(key in off)) return;
      el.value = String(off[key]);
    });
  }

  _closeMarkerEditor({ discard = true, silent = false } = {}) {
    if (this._editorKeyHandler) {
      window.removeEventListener('keydown', this._editorKeyHandler);
      this._editorKeyHandler = null;
    }
    try { this._editorViewer?.dispose?.(); } catch {}
    this._editorViewer = null;
    if (this._editorEl) {
      try { this._editorEl.remove(); } catch {}
      this._editorEl = null;
    }
    if (!discard && this._draftLook) {
      this._updateLook({ ...this._draftLook }, { rerenderLook: true });
      if (!silent) this._status(t('esp_marker_saved', 'Marker edits saved'), 'success');
    }
    this._draftLook = null;
    this._editorTool = 'move';
  }

  _mountPreview() {
    this._disposePreview();
    const stage = this.root?.querySelector('#esp-mesh-stage');
    if (!stage || !this._previewMesh) return;
    stage.innerHTML = '';
    this._meshViewer = mountMeshViewer(stage, this._previewMesh, {
      look: this._activeLook(),
      onDoubleClick: () => this._openMarkerEditor()
    });
    this._ensureExpandButton(stage);
  }

  _ensureExpandButton(stage) {
    if (!stage) return;
    let btn = stage.querySelector('.esp-preview-expand');
    if (!btn) {
      btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'esp-preview-expand';
      btn.title = t('esp_expand_preview', 'Expand');
      btn.setAttribute('aria-label', t('esp_expand_preview', 'Expand'));
      btn.textContent = '⤢';
      btn.addEventListener('click', (e) => {
        e.preventDefault();
        e.stopPropagation();
        this._openMarkerEditor();
      });
      stage.appendChild(btn);
    }
  }

  _syncPreviewLook() {
    if (this._meshViewer?.setLook) {
      this._meshViewer.setLook(this._activeLook());
      return;
    }
    if (this._previewMesh) this._mountPreview();
  }

  _patchPreviewStage() {
    const stage = this.root?.querySelector('#esp-mesh-stage');
    if (!stage) return;
    if (this._previewError) {
      stage.innerHTML = `<div class="esp-preview-empty">${this._escape(this._previewError)}</div>`;
      return;
    }
    if (!this._previewMesh) {
      stage.innerHTML = `<div class="esp-preview-empty">${this._escape(t('esp_preview_loading', 'Loading mesh...'))}</div>`;
    }
  }

  _bindParts() {
    const entryId = this.selectedEntryId;
    if (!entryId) return;
    this.root?.querySelectorAll('[data-part]').forEach((input) => {
      input.addEventListener('change', () => {
        const entry = this.entryMap.get(entryId);
        if (!this.selected.has(entryId)) this._selectEntry(entryId, true, { category: entry?.category || this.activeCategory });
        const sel = this.selected.get(entryId);
        const enabled = [...this.root.querySelectorAll('[data-part]:checked')].map((el) => el.getAttribute('data-part'));
        sel.partIds = new Set(enabled);
        this._patchPicksCount();
      });
    });
  }

  _bindCategoryRows() {
    const el = this.root?.querySelector('#esp-cat-list');
    if (!el) return;
    el.querySelectorAll('[data-cat-open]').forEach((btn) => {
      btn.addEventListener('click', () => {
        this._openCategory(btn.getAttribute('data-cat-open') || '');
      });
    });
    el.querySelectorAll('[data-cat-toggle]').forEach((box) => {
      const id = box.getAttribute('data-cat-toggle') || '';
      const total = catCount(this.categories.find((c) => catId(c) === id) || {});
      const picked = this._categoryPickedCount(id);
      box.checked = picked > 0 && picked >= total;
      box.indeterminate = picked > 0 && picked < total;
      box.addEventListener('click', (e) => e.stopPropagation());
      box.addEventListener('change', () => {
        if (box.checked) this._pickEntireCategory(id);
        else this._unpickCategory(id);
      });
    });
  }

  _patchCategories() {
    const el = this.root?.querySelector('#esp-cat-list');
    if (!el) return;
    el.innerHTML = this._renderCategories();
    this._bindCategoryRows();
  }

  _patchListHeader() {
    const header = this.root?.querySelector('.esp-list-title');
    if (!header) return;
    const count = this._isPicksView() && !this._isSearching()
      ? this.selected.size
      : this.totalMatches;
    header.textContent = `${this._listTitle()} (${count})`;
  }

  _patchEntryList() {
    const list = this.root?.querySelector('#esp-entry-list');
    if (!list) return;
    const top = list.scrollTop;
    list.innerHTML = this._renderEntries();
    list.scrollTop = top;
    this._bindEntryRows();
  }

  _patchDetails() {
    const pane = this.root?.querySelector('.esp-detail-pane');
    if (!pane) return;
    this._disposePreview();
    pane.innerHTML = `${this._renderDetails()}${this._renderLookEditor()}`;
    this._bindLookEditor();
    this._bindParts();
    this._mountPreview();
  }

  _rerender() {
    if (window.app?.currentSection !== 'esp') return;
    const host = document.getElementById('content-area');
    if (!host) return;
    this._disposePreview();
    host.innerHTML = `<div class="section-content">${this.render()}</div>`;
    this.onMount();
  }

  _patchPicksCount() {
    const label = this.root?.querySelector('#esp-build-label');
    if (label) label.textContent = this._createButtonLabel();
    const btn = this.root?.querySelector('#esp-build');
    btn?.toggleAttribute('disabled', this.loading);
    btn?.classList.toggle('esp-build--empty', this.selected.size === 0);
  }

  _patchPicksAndList() {
    this._patchPicksCount();
    this._patchCategories();
    if (this._isPicksView()) {
      this.queryEntries({ reset: true });
      return;
    }
    this._patchEntryList();
  }

  _syncSearchClear() {
    const btn = this.root?.querySelector('#esp-search-clear');
    if (btn) btn.hidden = !this.search;
  }

  _status(text, tone = 'info') {
    const message = text || '';
    if (!message) return;
    if (window.app && typeof window.app.showBanner === 'function') {
      window.app.showBanner({ type: tone || 'info', text: message });
    }
  }

  _escape(value) {
    return String(value ?? '')
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;');
  }

  _toHex(r, g, b) {
    const h = (v) => Math.round(Math.max(0, Math.min(1, v)) * 255).toString(16).padStart(2, '0');
    return `#${h(r)}${h(g)}${h(b)}`;
  }

  _fromHex(hex) {
    const n = (hex || '#00ff40').replace('#', '');
    return {
      r: parseInt(n.slice(0, 2), 16) / 255,
      g: parseInt(n.slice(2, 4), 16) / 255,
      b: parseInt(n.slice(4, 6), 16) / 255
    };
  }
}
