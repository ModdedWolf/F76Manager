import { escapeAttr, escapeHtml } from '../utils/htmlSafe.js';
import { mountMeshViewer } from '../utils/meshViewer.js';
import {
    applyDrag,
    applyHandPreset,
    applyLibraryPose,
    availableLibraryPoses,
    blendPoses,
    boneWorldPos,
    buildRig,
    computeWorld,
    describeDrag,
    findPoseProblems,
    fixPoseProblems,
    handleBones,
    hasFingers,
    HAND_PRESET_IDS,
    limitBone
} from '../utils/animPoseTools.js';

const PAGE_ID = 'anim-studio-page';
const ANIM_EXT = '.hkx';
const MAKE_FPS = 30;
const MAX_UNDO_STEPS = 100;
const EASING_OPTIONS = [
    { id: 'smooth', label: 'Smooth' },
    { id: 'linear', label: 'Linear' },
    { id: 'easeIn', label: 'Ease In' },
    { id: 'easeOut', label: 'Ease Out' },
    { id: 'step', label: 'Step (Hold)' }
];

function applyEasing(raw, easing) {
    const t = Math.max(0, Math.min(1, Number(raw) || 0));
    switch (String(easing || 'smooth').toLowerCase()) {
        case 'linear': return t;
        case 'easein':
        case 'ease-in':
            return t * t * t;
        case 'easeout':
        case 'ease-out':
            return 1 - Math.pow(1 - t, 3);
        case 'step':
        case 'hold':
            return t >= 0.9999 ? 1 : 0;
        default:
            return t * t * (3 - 2 * t);
    }
}

function cloneBoneMap(map) {
    const out = new Map();
    if (!map) return out;
    map.forEach((v, k) => out.set(k, {
        rx: Number(v.rx) || 0,
        ry: Number(v.ry) || 0,
        rz: Number(v.rz) || 0,
        tx: Number(v.tx) || 0,
        ty: Number(v.ty) || 0,
        tz: Number(v.tz) || 0
    }));
    return out;
}

function clampAxisVal(axis, val) {
    const num = Number(val);
    if (!Number.isFinite(num)) return 0;
    return axis.startsWith('r')
        ? Math.max(-180, Math.min(180, num))
        : Math.max(-80, Math.min(80, num));
}

export function isEditableAnimation(path) {
    const lower = String(path || '').replace(/\\/g, '/').toLowerCase();
    if (!lower.endsWith(ANIM_EXT)) return false;
    if (lower.includes('/behaviors/') || lower.includes('/characterassets/') || lower.includes('/character assets/')) return false;
    const file = lower.split('/').pop() || '';
    if (file.startsWith('skeleton') || file.includes('behavior') || file.includes('project')) return false;
    return true;
}

function b64ToF32(value) {
    const bin = atob(value || '');
    const bytes = new Uint8Array(bin.length);
    for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
    return new Float32Array(bytes.buffer, bytes.byteOffset, Math.floor(bytes.byteLength / 4));
}

function fmtSec(sec) {
    const s = Math.max(0, Number(sec) || 0);
    if (s < 10) return `${s.toFixed(1)}s`;
    const m = Math.floor(s / 60);
    const rem = Math.floor(s % 60);
    return `${m}:${String(rem).padStart(2, '0')}`;
}

const CATEGORIES = [
    { id: 'all', key: 'anim_studio_cat_all', fallback: 'All' },
    { id: 'emote', key: 'anim_studio_cat_emote', fallback: 'Emotes' },
    { id: 'idle', key: 'anim_studio_cat_idle', fallback: 'Idle' },
    { id: 'movement', key: 'anim_studio_cat_movement', fallback: 'Walk / Run' },
    { id: 'combat', key: 'anim_studio_cat_combat', fallback: 'Combat' },
    { id: 'furniture', key: 'anim_studio_cat_furniture', fallback: 'Sit / Craft' }
];

function tr(key, fallback, ...args) {
    if (typeof window._t === 'function') {
        const val = window._t(key, ...args);
        if (val && val !== key) return val;
    }
    let out = fallback;
    args.forEach((a, i) => { out = out.replace(`{${i}}`, String(a)); });
    return out;
}

function renderSwitch(id, label, checked, disabled = false, tip = '') {
    return `
        <div class="anim-switch-row"${tip ? ` title="${escapeAttr(tip)}"` : ''}>
            <span class="anim-switch-label">${escapeHtml(label)}</span>
            <label class="switch">
                <input type="checkbox" id="${escapeAttr(id)}" ${checked ? 'checked' : ''} ${disabled ? 'disabled' : ''}>
                <span class="slider"></span>
            </label>
        </div>
    `;
}

/**
 * Full-page 3D Animation Maker & Replacer integrated directly into BA2 Studio's native layout.
 */
export class AnimationStudio {
    constructor(manager) {
        this.manager = manager;
        this.requestId = 0;
        this.resetState();
    }

    resetState() {
        this.view = 'picker'; // 'picker' | 'studio'
        this.tab = 'replace'; // 'replace' | 'make'
        this.replaceKind = 'game'; // 'game' | 'file' | 'tweak'
        this.openedFromWorkspace = false;
        this.workspaceArchiveKey = '';
        this.workspaceArchiveRef = '';
        this.workspaceIsFolder = false;

        this.actors = [];
        this.pickerActor = 'all';
        this.pickerCategory = 'all';
        this.pickerSearch = '';
        this.pickerEntries = [];
        this.pickerTotal = 0;
        this.pickerLoading = false;
        this.hasGameData = true;

        this.swapEntries = [];
        this.swapTotal = 0;
        this.swapSearch = '';
        this.swapAllActors = false;
        this.swapSelectedPath = '';
        this.swapLoading = false;

        this.targetLoading = false;
        this.targetError = '';
        this.target = null;
        this.baseTrs = null;
        this.refTrs = null;
        this.useRestPoseBase = false;

        this.sourceLoading = false;
        this.sourceError = '';
        this.sourceInfo = null;

        this.tweak = { speed: 1, reverse: false, freeze: false, freezeFraction: 0, smoothLoop: false };

        this.makeDuration = 2.0;
        this.makeFps = MAKE_FPS;
        this.makeFrame = 0;
        this.makePlaybackSpeed = 1.0;
        this.makeSmoothLoop = true;
        this.autoKey = true;
        this.onionSkin = false;
        this.keyframes = [];
        this.workingPose = new Map();
        this.workingDirty = false;
        this.copiedPose = null;
        this.undoStack = [];
        this.redoStack = [];
        this._pendingUndo = null;
        this.selectedKfIndex = 0;
        this.selectedPartId = '';
        this.selectedBoneIndex = 0;
        this.makePlaying = false;
        this.makeLooping = true;
        this.makeTime = 0;
        this.makeLastTs = 0;
        this.makeRaf = 0;

        this.rig = null;
        this.poseMode = 'move'; // 'move' (drag-to-pose) | 'rotate' (turn selected joint)
        this.lockFeet = true;
        this.naturalLimits = true;
        this.handSide = 'both';
        this.poseProblems = [];
        this._poseDrag = null;

        this.viewer = null;
        this.showModel = true;
        this.showSkeleton = false;
        this.vanillaOnly = false;
        try { this.vanillaOnly = localStorage.getItem('f76_anim_vanilla_only') === '1'; } catch (_) { }
        this.previewRaf = 0;

        this.applying = false;
        this.modName = '';
        this.statusNote = '';
        this.statusKind = '';
        this._pendingLoad = null;
    }

    get page() {
        return document.getElementById(PAGE_ID);
    }

    post(msg) {
        window.chrome?.webview?.postMessage(msg);
    }

    /** Prepares studio state before BundleManager renders the full page. */
    prepareOpen({ entryPath = '', tab = 'replace', fromWorkspace = false } = {}) {
        this.disposeView();
        this.resetState();

        this.tab = tab === 'make' ? 'make' : 'replace';
        this.openedFromWorkspace = Boolean(fromWorkspace && entryPath);
        if (this.openedFromWorkspace && this.manager) {
            this.workspaceArchiveKey = this.manager.getArchiveSelectionKey() || '';
            this.workspaceArchiveRef = this.manager.getInspectedSourceRef() || '';
            this.workspaceIsFolder = Boolean(this.manager.inspectedFolderPath);
        }

        if (entryPath && this.openedFromWorkspace) {
            this.view = 'studio';
            this.targetLoading = true;
            this._pendingLoad = {
                kind: 'target',
                archive: this.workspaceArchiveRef,
                entryPath: this.manager.normalizeBa2InternalPath(entryPath),
                isFolder: this.workspaceIsFolder
            };
        } else {
            this.view = 'picker';
            this._pendingLoad = { kind: 'catalog' };
        }
    }

    disposeView() {
        this.stopMakeLoop();
        this.stopPreviewLoop();
        if (this.viewer) {
            try { this.viewer.dispose(); } catch (_) { }
            this.viewer = null;
        }
        if (this._onKey) {
            document.removeEventListener('keydown', this._onKey, true);
            this._onKey = null;
        }
        clearTimeout(this._searchTimer);
        clearTimeout(this._swapTimer);
        clearTimeout(this._tweakTimer);
        clearTimeout(this._filmTimer);
    }

    close() {
        this.disposeView();
        this.post({ type: 'ANIM_STUDIO_SET_OPEN', open: false });
        if (this.manager) {
            this.manager.isAnimationStudio = false;
            this.manager.refresh();
        }
    }

    /** Renders the full-page view inside #content-area[data-active-section="bundle"]. */
    renderPage() {
        return `
            <div class="mods-page anim-studio-page animate-fade" id="${PAGE_ID}">
                <div class="mods-toolbar anim-studio-toolbar">
                    <div class="toolbar-left bundle-wizard-nav anim-studio-nav">
                        <button type="button" class="btn-icon" id="anim-btn-back" title="${escapeAttr(tr('back', 'Back'))}">
                            <i data-lucide="arrow-left"></i>
                        </button>
                        <div class="header-with-icon anim-studio-title-wrap">
                            <i data-lucide="clapperboard" class="anim-studio-title-icon"></i>
                            <h2 class="bundle-wizard-title">${escapeHtml(tr('anim_studio_title', 'Animation Studio'))}</h2>
                        </div>
                        <div class="anim-studio-target-pill" id="anim-target-pill" ${this.view === 'studio' && this.target ? '' : 'hidden'}>
                            <span id="anim-target-pill-text">${this.target ? escapeHtml(`${this.target.actorLabel} · ${this.target.friendlyName}`) : ''}</span>
                            <button type="button" class="bundle-text-btn" id="anim-btn-change-target">
                                <i data-lucide="repeat"></i>
                                <span>${escapeHtml(tr('anim_studio_change_target', 'Change'))}</span>
                            </button>
                        </div>
                    </div>
                    <div class="tool-buttons mods-toolbar-actions anim-toolbar-right" id="anim-toolbar-actions"></div>
                </div>
                <div class="anim-studio-status-bar" id="anim-status-bar" ${this.statusNote ? '' : 'hidden'}>
                    <span class="anim-status-text anim-status-text--${escapeAttr(this.statusKind || 'info')}" id="anim-status-text">${escapeHtml(this.statusNote)}</span>
                </div>
                <div class="anim-studio-content" id="anim-studio-content"></div>
            </div>
        `;
    }

    onMount() {
        const page = this.page;
        if (!page) return;
        this.disposeView();
        this.post({ type: 'ANIM_STUDIO_SET_OPEN', open: true });

        this._onKey = (e) => {
            if (!this.page) return;
            const inField = ['INPUT', 'SELECT', 'TEXTAREA'].includes(document.activeElement?.tagName);
            if (e.key === 'Escape' && !this.applying) {
                e.stopPropagation();
                if (this.view === 'studio' && !this.openedFromWorkspace) {
                    this.returnToPicker();
                } else {
                    this.close();
                }
                return;
            }
            if (this.view !== 'studio' || !this.target) return;

            const ctrl = e.ctrlKey || e.metaKey;
            if (this.tab === 'make' && ctrl && !inField) {
                const k = e.key.toLowerCase();
                if (k === 'z' && !e.shiftKey) {
                    e.preventDefault();
                    this.undo();
                    return;
                }
                if (k === 'y' || (k === 'z' && e.shiftKey)) {
                    e.preventDefault();
                    this.redo();
                    return;
                }
                if (k === 'c') {
                    e.preventDefault();
                    this.copyCurrentPose();
                    return;
                }
                if (k === 'v') {
                    e.preventDefault();
                    this.pasteCopiedPose();
                    return;
                }
            }

            if (inField) return;

            if (e.key === ' ') {
                e.preventDefault();
                this.togglePlayback();
            } else if (this.tab === 'make') {
                if (e.key === ',' || e.key === 'ArrowLeft') {
                    e.preventDefault();
                    this.stepFrame(-1);
                } else if (e.key === '.' || e.key === 'ArrowRight') {
                    e.preventDefault();
                    this.stepFrame(1);
                } else if (e.key === '[') {
                    e.preventDefault();
                    this.jumpToAdjacentKeyframe(-1);
                } else if (e.key === ']') {
                    e.preventDefault();
                    this.jumpToAdjacentKeyframe(1);
                } else if (e.key === 'Home') {
                    e.preventDefault();
                    this.goToFrame(0);
                } else if (e.key === 'End') {
                    e.preventDefault();
                    this.goToFrame(this.getTotalFrames());
                } else if (e.key.toLowerCase() === 'k') {
                    e.preventDefault();
                    this.commitKeyframeAtCurrentFrame('Save Keyframe');
                } else if (e.key === 'Delete') {
                    e.preventDefault();
                    this.deleteKeyframeAtCurrentFrame();
                }
            }
        };
        document.addEventListener('keydown', this._onKey, true);

        page.querySelector('#anim-btn-back')?.addEventListener('click', () => {
            if (this.applying) return;
            if (this.view === 'studio' && !this.openedFromWorkspace) {
                this.returnToPicker();
            } else {
                this.close();
            }
        });
        page.querySelector('#anim-btn-change-target')?.addEventListener('click', () => {
            this.returnToPicker();
        });

        this.renderBody();

        if (this._pendingLoad) {
            const pending = this._pendingLoad;
            this._pendingLoad = null;
            if (pending.kind === 'target') {
                this.loadTarget(pending);
            } else if (pending.kind === 'catalog') {
                this.requestCatalog('picker', true);
            }
        }
    }

    returnToPicker() {
        if (this.applying) return;
        this.stopMakeLoop();
        this.stopPreviewLoop();
        if (this.viewer) { try { this.viewer.dispose(); } catch (_) { } this.viewer = null; }
        this.view = 'picker';
        this.renderBody();
        if (this.actors.length === 0 || this.pickerEntries.length === 0) {
            this.requestCatalog('picker', this.actors.length === 0);
        } else {
            const entriesEl = this.page?.querySelector('#anim-picker-entries');
            const actorsEl = this.page?.querySelector('#anim-picker-actors-list');
            if (entriesEl) entriesEl.scrollTop = this.pickerScrollTop || 0;
            if (actorsEl) actorsEl.scrollTop = this.pickerActorsScrollTop || 0;
        }
    }

    updateHeader() {
        const page = this.page;
        if (!page) return;
        const pill = page.querySelector('#anim-target-pill');
        const text = page.querySelector('#anim-target-pill-text');
        if (pill && text) {
            if (this.view === 'studio' && this.target) {
                pill.hidden = false;
                text.textContent = `${this.target.actorLabel} · ${this.target.friendlyName}`;
                text.title = this.target.entryPath;
            } else {
                pill.hidden = true;
            }
        }
        const bar = page.querySelector('#anim-status-bar');
        const stText = page.querySelector('#anim-status-text');
        if (bar && stText) {
            bar.hidden = !this.statusNote;
            stText.textContent = this.statusNote;
            stText.className = `anim-status-text anim-status-text--${this.statusKind || 'info'}`;
        }
        this.renderToolbarActions();
    }

    renderToolbarActions() {
        const actions = this.page?.querySelector('#anim-toolbar-actions');
        if (!actions) return;
        if (this.view === 'picker') {
            actions.innerHTML = `
                <button type="button" class="btn-secondary" id="anim-picker-browse-pc">
                    <i data-lucide="folder-open"></i>
                    <span>${escapeHtml(tr('anim_studio_pick_from_pc', 'Open .hkx from PC...'))}</span>
                </button>
            `;
            actions.querySelector('#anim-picker-browse-pc')?.addEventListener('click', () => {
                this.targetRequestId = ++this.requestId;
                this.view = 'studio';
                this.targetLoading = true;
                this.targetError = '';
                this.renderBody();
                this.post({ type: 'ANIM_STUDIO_PICK_TARGET_FILE', requestId: this.targetRequestId });
            });
            if (window.lucide) window.lucide.createIcons();
            return;
        }

        if (!this.target) {
            actions.innerHTML = '';
            return;
        }

        const disabled = this.canApply() ? '' : 'disabled';
        if (this.openedFromWorkspace) {
            actions.innerHTML = `
                <button type="button" class="btn-secondary" id="anim-btn-export-hkx" ${disabled}>
                    <i data-lucide="download"></i>
                    <span>${escapeHtml(tr('anim_studio_save_hkx', 'Save .hkx'))}</span>
                </button>
                <button type="button" class="btn-secondary btn-deploy-primary" id="anim-btn-apply-stage" ${disabled}>
                    <i data-lucide="check"></i>
                    <span>${escapeHtml(this.applying ? tr('anim_studio_building', 'Building...') : tr('anim_studio_apply_ba2', 'Apply to BA2'))}</span>
                </button>
            `;
        } else {
            actions.innerHTML = `
                <div class="anim-modname-wrap">
                    <span class="anim-modname-label">${escapeHtml(tr('anim_studio_mod_name', 'Mod Name'))}</span>
                    <input type="text" id="anim-mod-name-input" class="bundle-field anim-modname-input" value="${escapeAttr(this.modName)}" placeholder="MyCustomAnimation" spellcheck="false">
                </div>
                <button type="button" class="btn-secondary" id="anim-btn-export-hkx" ${disabled}>
                    <i data-lucide="download"></i>
                    <span>${escapeHtml(tr('anim_studio_save_hkx', 'Save .hkx'))}</span>
                </button>
                <button type="button" class="btn-secondary btn-deploy-primary" id="anim-btn-install-ba2" ${disabled}>
                    <i data-lucide="package-check"></i>
                    <span>${escapeHtml(this.applying ? tr('anim_studio_building', 'Building...') : tr('anim_studio_build_mod', 'Build & Add Mod (.ba2)'))}</span>
                </button>
            `;
        }

        actions.querySelector('#anim-mod-name-input')?.addEventListener('input', (e) => { this.modName = e.target.value; });
        actions.querySelector('#anim-btn-apply-stage')?.addEventListener('click', () => this.apply('stage'));
        actions.querySelector('#anim-btn-install-ba2')?.addEventListener('click', () => this.apply('install_ba2'));
        actions.querySelector('#anim-btn-export-hkx')?.addEventListener('click', () => this.apply('export_hkx'));
        if (window.lucide) window.lucide.createIcons();
    }

    renderBody() {
        const content = this.page?.querySelector('#anim-studio-content');
        if (!content) return;
        this.updateHeader();
        if (this.view === 'picker') {
            content.innerHTML = this.renderPickerHtml();
            this.bindPickerEvents();
        } else {
            content.innerHTML = this.renderStudioHtml();
            this.bindStudioEvents();
            if (this.target && !this.targetLoading) {
                this.mountViewport();
                this.syncStudioPanel();
            }
        }
        if (window.lucide) window.lucide.createIcons();
    }

    // =========================================================================
    // VIEW A: Game Animation Grabber
    // =========================================================================

    renderPickerHtml() {
        const actorItems = [
            { id: 'all', label: tr('anim_studio_all_actors', 'All Characters & Creatures'), count: this.actors.reduce((a, b) => a + b.count, 0) },
            ...this.actors
        ];
        return `
            <div class="anim-picker-wrap">
                <div class="anim-picker-grid">
                    <aside class="anim-picker-actors">
                        <div class="anim-picker-actors-head">${escapeHtml(tr('anim_studio_actors_label', 'Character / Creature'))}</div>
                        <div class="anim-picker-actors-list" id="anim-picker-actors-list">
                            ${actorItems.map(a => `
                                <button type="button" class="anim-actor-btn${this.pickerActor === a.id ? ' active' : ''}" data-actor="${escapeAttr(a.id)}">
                                    <span class="anim-actor-name">${escapeHtml(a.label)}</span>
                                    <span class="anim-actor-count">${a.count.toLocaleString()}</span>
                                </button>
                            `).join('')}
                        </div>
                    </aside>
                    <section class="anim-picker-list-col">
                        <div class="anim-picker-controls">
                            <div class="search-box anim-search-box">
                                <i data-lucide="search"></i>
                                <input type="text" id="anim-picker-search" placeholder="${escapeAttr(tr('anim_studio_search_placeholder', 'Search Animations'))}" value="${escapeAttr(this.pickerSearch)}" autocomplete="off" spellcheck="false">
                                <button type="button" class="search-clear" id="anim-picker-search-clear" title="${escapeAttr(tr('clear_search', 'Clear search'))}" aria-label="${escapeAttr(tr('clear_search', 'Clear search'))}">
                                    <i data-lucide="x"></i>
                                </button>
                            </div>
                            <div class="interface-tabs anim-seg-tabs" id="anim-picker-cats">
                                ${CATEGORIES.map(c => `
                                    <button type="button" class="interface-tab${this.pickerCategory === c.id ? ' active' : ''}" data-cat="${c.id}">
                                        ${escapeHtml(tr(c.key, c.fallback))}
                                    </button>
                                `).join('')}
                            </div>
                        </div>
                        <div class="anim-entries-list" id="anim-picker-entries">
                            ${this.renderPickerEntriesHtml()}
                        </div>
                    </section>
                </div>
            </div>
        `;
    }

    renderPickerEntriesHtml() {
        if (this.pickerLoading) {
            return `<div class="anim-empty-state">${escapeHtml(tr('anim_studio_scanning', 'Loading Fallout 76 animations...'))}</div>`;
        }
        if (!this.hasGameData) {
            return `
                <div class="anim-empty-state">
                    <p>${escapeHtml(tr('anim_studio_no_game_data', 'Could not find SeventySix - Animations.ba2 in your game Data folder. Check your Game Path in Settings, or click Open .hkx from PC above.'))}</p>
                </div>
            `;
        }
        if (this.pickerEntries.length === 0) {
            return `<div class="anim-empty-state">${escapeHtml(tr('anim_studio_no_matches', 'No animations match that search. Try a shorter word or switch category to All.'))}</div>`;
        }
        const rows = this.pickerEntries.map((e, idx) => `
            <button type="button" class="anim-entry-row" data-pick-idx="${idx}">
                <div class="anim-entry-main">
                    <span class="anim-entry-title">${escapeHtml(e.friendlyName)}</span>
                    <span class="anim-entry-sub">${escapeHtml(e.actorLabel)} · ${escapeHtml(e.name)}</span>
                </div>
                <span class="anim-entry-badge">${escapeHtml(e.category)}</span>
                <i data-lucide="chevron-right" class="anim-entry-arrow"></i>
            </button>
        `).join('');
        const more = this.pickerTotal > this.pickerEntries.length
            ? `<div class="anim-more-hint">${escapeHtml(tr('anim_studio_showing_subset', 'Showing {0} of {1} animations - type in the search box to narrow it down.', this.pickerEntries.length.toLocaleString(), this.pickerTotal.toLocaleString()))}</div>`
            : '';
        return rows + more;
    }

    bindPickerEvents() {
        const root = this.page?.querySelector('#anim-studio-content');
        if (!root) return;

        root.querySelector('#anim-picker-actors-list')?.addEventListener('click', (e) => {
            const btn = e.target.closest('[data-actor]');
            if (!btn) return;
            this.pickerActor = btn.dataset.actor;
            root.querySelectorAll('.anim-actor-btn').forEach(b => b.classList.toggle('active', b === btn));
            this.requestCatalog('picker', false);
        });

        root.querySelector('#anim-picker-cats')?.addEventListener('click', (e) => {
            const btn = e.target.closest('[data-cat]');
            if (!btn) return;
            this.pickerCategory = btn.dataset.cat;
            root.querySelectorAll('#anim-picker-cats [data-cat]').forEach(b => b.classList.toggle('active', b === btn));
            this.requestCatalog('picker', false);
        });

        const pickerSearchInput = root.querySelector('#anim-picker-search');
        const pickerSearchClear = root.querySelector('#anim-picker-search-clear');
        pickerSearchInput?.addEventListener('input', (e) => {
            this.pickerSearch = e.target.value;
            clearTimeout(this._searchTimer);
            this._searchTimer = setTimeout(() => this.requestCatalog('picker', false), 140);
        });
        pickerSearchClear?.addEventListener('click', () => {
            if (!pickerSearchInput) return;
            const hadValue = Boolean(pickerSearchInput.value || this.pickerSearch);
            pickerSearchInput.value = '';
            this.pickerSearch = '';
            clearTimeout(this._searchTimer);
            if (hadValue) this.requestCatalog('picker', false);
            pickerSearchInput.focus();
        });

        root.querySelector('#anim-picker-entries')?.addEventListener('click', (e) => {
            const row = e.target.closest('[data-pick-idx]');
            if (!row) return;
            const entry = this.pickerEntries[Number(row.dataset.pickIdx)];
            if (!entry) return;
            this.pickerScrollTop = root.querySelector('#anim-picker-entries')?.scrollTop || 0;
            this.pickerActorsScrollTop = root.querySelector('#anim-picker-actors-list')?.scrollTop || 0;
            this.openedFromWorkspace = false;
            this.view = 'studio';
            this.renderBody();
            this.loadTarget({ archive: entry.archive, entryPath: entry.path, isFolder: false });
        });
    }

    requestCatalog(purpose, includeActors) {
        const reqId = ++this.requestId;
        if (purpose === 'picker') {
            this.pickerRequestId = reqId;
            this.pickerLoading = true;
            const list = this.page?.querySelector('#anim-picker-entries');
            if (list) list.innerHTML = this.renderPickerEntriesHtml();
            this.post({
                type: 'ANIM_STUDIO_CATALOG',
                requestId: reqId,
                actor: this.pickerActor,
                category: this.pickerCategory,
                search: this.pickerSearch,
                includeActors,
                limit: 200
            });
        } else {
            this.swapRequestId = reqId;
            this.swapLoading = true;
            const list = this.page?.querySelector('#anim-swap-list');
            if (list) list.innerHTML = `<div class="anim-empty-state">${escapeHtml(tr('preview_loading', 'Loading...'))}</div>`;
            this.post({
                type: 'ANIM_STUDIO_CATALOG',
                requestId: reqId,
                actor: this.swapAllActors ? 'all' : (this.target?.actorId || 'all'),
                category: 'all',
                search: this.swapSearch,
                includeActors: false,
                limit: 150
            });
        }
    }

    loadTarget({ archive, entryPath, isFolder }) {
        this.targetLoading = true;
        this.targetError = '';
        this.target = null;
        this.sourceInfo = null;
        this.sourceError = '';
        this.statusNote = '';
        this.targetRequestId = ++this.requestId;
        this.renderBody();
        this.post({
            type: 'ANIM_STUDIO_LOAD_TARGET',
            requestId: this.targetRequestId,
            archive,
            entryPath,
            isFolder,
            vanillaOnly: this.vanillaOnly
        });
    }

    // =========================================================================
    // VIEW B: Full-Page 3D Animation Studio
    // =========================================================================

    renderStudioHtml() {
        if (this.targetLoading) {
            return `<div class="anim-loading-stage"><div class="anim-empty-state">${escapeHtml(tr('anim_studio_loading_target', 'Loading 3D model and skeleton...'))}</div></div>`;
        }
        if (this.targetError || !this.target) {
            return `
                <div class="anim-loading-stage">
                    <div class="anim-empty-state anim-error-text">${escapeHtml(this.targetError || tr('anim_studio_load_failed', 'Could not load animation.'))}</div>
                    <button type="button" class="btn-secondary" id="anim-btn-back-picker">${escapeHtml(tr('anim_studio_pick_another', 'Pick Another Animation'))}</button>
                </div>
            `;
        }

        const hasShapes = Array.isArray(this.target.mesh?.shapes) && this.target.mesh.shapes.length > 0;
        return `
            <div class="anim-studio-workspace">
                <div class="anim-stage-col">
                    <div class="anim-pose-bar" id="anim-pose-tools" ${this.tab === 'make' && this.rig ? '' : 'hidden'}>
                        <div class="interface-tabs anim-seg-tabs" role="radiogroup">
                            <button type="button" class="interface-tab${this.poseMode === 'move' ? ' active' : ''}" data-pose-mode="move" title="${escapeAttr(tr('anim_studio_mode_move_tip', 'Drag a hand, foot, head or the hips and the body follows'))}">
                                <i data-lucide="move"></i><span>${escapeHtml(tr('anim_studio_mode_move', 'Move'))}</span>
                            </button>
                            <button type="button" class="interface-tab${this.poseMode === 'rotate' ? ' active' : ''}" data-pose-mode="rotate" title="${escapeAttr(tr('anim_studio_mode_rotate_tip', 'Drag the selected joint to turn it (Shift = twist)'))}">
                                <i data-lucide="rotate-cw"></i><span>${escapeHtml(tr('anim_studio_mode_rotate', 'Rotate'))}</span>
                            </button>
                        </div>
                        <div class="anim-pose-switches">
                            ${renderSwitch('anim-toggle-lockfeet', tr('anim_studio_lock_feet', 'Lock Feet'), this.lockFeet, false, tr('anim_studio_lock_feet_tip', 'Keep the feet planted when you move the hips'))}
                            ${renderSwitch('anim-toggle-limits', tr('anim_studio_limits', 'Natural Limits'), this.naturalLimits, false, tr('anim_studio_limits_tip', 'Stop joints turning further than a real body can'))}
                        </div>
                    </div>
                    <div class="anim-stage-wrap">
                        <div class="anim-stage-canvas" id="anim-3d-stage"></div>
                        <div class="anim-stage-badge" id="anim-stage-badge"></div>
                        <div class="anim-stage-tip" id="anim-stage-tip" ${this.tab === 'make' ? '' : 'hidden'}>${escapeHtml(this.stageTipText())}</div>
                    </div>
                    <div class="ba2-mesh-anim anim-transport-bar">
                        <button type="button" class="ba2-audio-play" id="anim-play-btn" title="Play / Pause (Space)">
                            <span id="anim-icon-play" hidden><i data-lucide="play"></i></span>
                            <span id="anim-icon-pause"><i data-lucide="pause"></i></span>
                        </button>
                        <input type="range" class="ba2-audio-slider ba2-mesh-anim-seek" id="anim-seek-slider" min="0" max="1000" value="0" step="1" style="--value: 0%">
                        <span class="ba2-audio-time" id="anim-time-label">0.0s / ${escapeHtml(fmtSec(this.target.duration))}</span>
                        <button type="button" class="ba2-audio-icon-btn ba2-audio-icon-btn--on" id="anim-loop-btn" title="${escapeAttr(tr('preview_audio_loop', 'Loop'))}">
                            <i data-lucide="repeat"></i>
                        </button>
                    </div>
                    <div class="anim-filmstrip" id="anim-filmstrip" ${this.tab === 'make' ? '' : 'hidden'}>
                        <div class="anim-filmstrip-head">
                            <span class="anim-filmstrip-title">${escapeHtml(tr('anim_studio_frames', 'Frames'))}</span>
                            <span class="anim-filmstrip-hint">${escapeHtml(tr('anim_studio_frames_hint', 'Click any frame to jump to it and fix it. Gold marks are your saved poses.'))}</span>
                        </div>
                        <div class="anim-filmstrip-track" id="anim-filmstrip-track"></div>
                    </div>
                    <div class="ba2-preview-mesh-tools anim-stage-tools">
                        ${hasShapes ? `
                            <button type="button" class="bundle-text-btn${this.showModel ? ' ba2-preview-mesh-tool--on' : ''}" id="anim-toggle-model">
                                ${escapeHtml(tr('anim_studio_3d_model', '3D Model'))}
                            </button>` : ''}
                        <button type="button" class="bundle-text-btn${this.showSkeleton || !hasShapes ? ' ba2-preview-mesh-tool--on' : ''}" id="anim-toggle-skel">
                            ${escapeHtml(tr('anim_studio_joints', 'Joints'))}
                        </button>
                        <button type="button" class="bundle-text-btn${this.vanillaOnly ? ' ba2-preview-mesh-tool--on' : ''}" id="anim-toggle-vanilla" title="${escapeAttr(tr('anim_studio_vanilla_only_tip', 'Load default Fallout 76 mesh & texture BA2s only (ignore installed mods)'))}">
                            ${escapeHtml(tr('anim_studio_vanilla_only', 'Vanilla Only'))}
                        </button>
                        <button type="button" class="bundle-text-btn${this.onionSkin ? ' ba2-preview-mesh-tool--on' : ''}" id="anim-toggle-onion" ${this.tab === 'make' ? '' : 'hidden'} title="Show ghost skeleton of previous (orange) and next (blue) keyframes">
                            <i data-lucide="layers"></i>
                            <span>${escapeHtml(tr('anim_studio_onion_skin', 'Ghost'))}</span>
                        </button>
                        <div class="anim-cam-presets">
                            <button type="button" class="bundle-text-btn anim-cam-btn" data-cam-preset="front" title="Front View">Front</button>
                            <button type="button" class="bundle-text-btn anim-cam-btn" data-cam-preset="side" title="Side View">Side</button>
                            <button type="button" class="bundle-text-btn anim-cam-btn" data-cam-preset="back" title="Back View">Back</button>
                            <button type="button" class="bundle-text-btn anim-cam-btn" data-cam-preset="top" title="Top View">Top</button>
                            <button type="button" class="bundle-text-btn anim-cam-btn" id="anim-reset-cam" title="${escapeAttr(tr('preview_reset_view', 'Reset View'))}">
                                ${escapeHtml(tr('preview_reset_view', 'Reset'))}
                            </button>
                        </div>
                        <span class="anim-meta-inline">${escapeHtml(`${this.target.skeleton.names.length} bones · ${fmtSec(this.target.duration)}`)}</span>
                    </div>
                </div>
                <div class="anim-controls-col">
                    <div class="interface-tabs anim-mode-tabs" role="tablist">
                        <button type="button" class="interface-tab anim-mode-tab${this.tab === 'replace' ? ' active' : ''}" data-studio-tab="replace" role="tab" aria-selected="${this.tab === 'replace'}">
                            <i data-lucide="replace"></i>
                            <span>${escapeHtml(tr('anim_studio_tab_replace', 'Replace Animation'))}</span>
                        </button>
                        <button type="button" class="interface-tab anim-mode-tab${this.tab === 'make' ? ' active' : ''}" data-studio-tab="make" role="tab" aria-selected="${this.tab === 'make'}">
                            <i data-lucide="pen-line"></i>
                            <span>${escapeHtml(tr('anim_studio_tab_make', 'Make Animation'))}</span>
                        </button>
                    </div>
                    <div class="anim-controls-body" id="anim-controls-body"></div>
                </div>
            </div>
        `;
    }

    bindStudioEvents() {
        const root = this.page?.querySelector('#anim-studio-content');
        if (!root) return;

        root.querySelector('#anim-btn-back-picker')?.addEventListener('click', () => {
            this.view = 'picker';
            this.renderBody();
            this.requestCatalog('picker', this.actors.length === 0);
        });

        root.querySelectorAll('[data-studio-tab]').forEach(btn => {
            btn.addEventListener('click', () => {
                const next = btn.dataset.studioTab;
                if (next === this.tab) return;
                this.tab = next;
                root.querySelectorAll('[data-studio-tab]').forEach(b => {
                    b.classList.toggle('active', b === btn);
                    b.setAttribute('aria-selected', String(b === btn));
                });
                if (this.tab === 'make') {
                    this.showSkeleton = true;
                    this.viewer?.setShowSkeleton(true, this.showModel);
                    root.querySelector('#anim-toggle-skel')?.classList.add('ba2-preview-mesh-tool--on');
                    const tip = root.querySelector('#anim-stage-tip');
                    if (tip) tip.hidden = false;
                    const onionBtn = root.querySelector('#anim-toggle-onion');
                    if (onionBtn) onionBtn.hidden = false;
                    const poseTools = root.querySelector('#anim-pose-tools');
                    if (poseTools) poseTools.hidden = !this.rig;
                    const film = root.querySelector('#anim-filmstrip');
                    if (film) film.hidden = false;
                    if (this.keyframes.length === 0) this.initDefaultKeyframes();
                    else this.goToFrame(this.makeFrame, { skipPanelSync: true });
                } else {
                    this.stopMakeLoop();
                    this.viewer?.setSelectedBone(-1);
                    this.viewer?.setGhostPoses(null, null);
                    const tip = root.querySelector('#anim-stage-tip');
                    if (tip) tip.hidden = true;
                    const onionBtn = root.querySelector('#anim-toggle-onion');
                    if (onionBtn) onionBtn.hidden = true;
                    const poseTools = root.querySelector('#anim-pose-tools');
                    if (poseTools) poseTools.hidden = true;
                    const film = root.querySelector('#anim-filmstrip');
                    if (film) film.hidden = true;
                    this.viewer?.setBoneMarkers([], []);
                    this.restoreReplacePreview();
                }
                this.syncStudioPanel();
                this.renderToolbarActions();
            });
        });

        root.querySelector('#anim-play-btn')?.addEventListener('click', () => this.togglePlayback());
        root.querySelector('#anim-seek-slider')?.addEventListener('input', (e) => {
            const frac = Number(e.target.value) / 1000;
            if (this.tab === 'make') {
                const targetFrame = Math.round(frac * this.getTotalFrames());
                this.goToFrame(targetFrame);
            } else if (this.viewer) {
                this.viewer.pause();
                this.viewer.seek(frac * this.viewer.getDuration());
                this.syncTransportUi();
            }
        });

        root.querySelector('#anim-loop-btn')?.addEventListener('click', (e) => {
            const btn = e.currentTarget;
            if (this.tab === 'make') {
                this.makeLooping = !this.makeLooping;
                btn.classList.toggle('ba2-audio-icon-btn--on', this.makeLooping);
            } else if (this.viewer) {
                const next = !this.viewer.isLooping();
                this.viewer.setLoop(next);
                btn.classList.toggle('ba2-audio-icon-btn--on', next);
            }
        });

        root.querySelector('#anim-toggle-model')?.addEventListener('click', (e) => {
            this.showModel = !this.showModel;
            if (!this.showModel) this.showSkeleton = true;
            e.currentTarget.classList.toggle('ba2-preview-mesh-tool--on', this.showModel);
            root.querySelector('#anim-toggle-skel')?.classList.toggle('ba2-preview-mesh-tool--on', this.showSkeleton);
            this.viewer?.setShowModel(this.showModel);
            this.viewer?.setShowSkeleton(this.showSkeleton, this.showModel);
        });

        root.querySelector('#anim-toggle-skel')?.addEventListener('click', (e) => {
            const hasShapes = Array.isArray(this.target?.mesh?.shapes) && this.target.mesh.shapes.length > 0;
            if (!hasShapes) return;
            this.showSkeleton = !this.showSkeleton;
            e.currentTarget.classList.toggle('ba2-preview-mesh-tool--on', this.showSkeleton);
            this.viewer?.setShowSkeleton(this.showSkeleton, this.showModel);
        });

        root.querySelector('#anim-toggle-vanilla')?.addEventListener('click', (e) => {
            if (!this.target) return;
            this.vanillaOnly = !this.vanillaOnly;
            try { localStorage.setItem('f76_anim_vanilla_only', this.vanillaOnly ? '1' : '0'); } catch (_) { }
            e.currentTarget.classList.toggle('ba2-preview-mesh-tool--on', this.vanillaOnly);
            this.modelReloadRequestId = ++this.requestId;
            this.post({
                type: 'ANIM_STUDIO_RELOAD_MODEL',
                requestId: this.modelReloadRequestId,
                vanillaOnly: this.vanillaOnly
            });
        });

        root.querySelector('#anim-toggle-onion')?.addEventListener('click', (e) => {
            this.onionSkin = !this.onionSkin;
            e.currentTarget.classList.toggle('ba2-preview-mesh-tool--on', this.onionSkin);
            this.updateOnionSkin();
        });

        root.querySelectorAll('[data-cam-preset]').forEach(btn => {
            btn.addEventListener('click', () => this.viewer?.setCameraPreset(btn.dataset.camPreset));
        });

        root.querySelector('#anim-reset-cam')?.addEventListener('click', () => {
            this.viewer?.reset();
            this.scheduleFilmstrip();
        });
        root.querySelectorAll('[data-cam-preset]').forEach(btn => btn.addEventListener('click', () => this.scheduleFilmstrip()));

        root.querySelectorAll('[data-pose-mode]').forEach(btn => {
            btn.addEventListener('click', () => {
                this.poseMode = btn.dataset.poseMode === 'rotate' ? 'rotate' : 'move';
                root.querySelectorAll('[data-pose-mode]').forEach(b => b.classList.toggle('active', b === btn));
                const tip = root.querySelector('#anim-stage-tip');
                if (tip) tip.textContent = this.stageTipText();
                this.updatePoseCheck();
            });
        });
        root.querySelector('#anim-toggle-lockfeet')?.addEventListener('change', (e) => {
            this.lockFeet = e.currentTarget.checked;
        });
        root.querySelector('#anim-toggle-limits')?.addEventListener('change', (e) => {
            this.naturalLimits = e.currentTarget.checked;
        });

        root.querySelector('#anim-filmstrip-track')?.addEventListener('click', (e) => {
            const cell = e.target.closest('[data-film-frame]');
            if (!cell) return;
            this.goToFrame(Number(cell.dataset.filmFrame));
        });
    }

    stageTipText() {
        if (this.poseMode === 'move' && this.rig) {
            return tr('anim_studio_tip_move', 'Drag the gold joints to pose · Click a joint to select it · Drag empty space to orbit');
        }
        return tr('anim_studio_click_joint_tip', 'Drag to orbit · Click joint to select · Drag green joint to rotate (Shift = twist)');
    }

    mountViewport() {
        const stage = this.page?.querySelector('#anim-3d-stage');
        if (!stage || !this.target?.mesh) return;
        if (this.viewer) { try { this.viewer.dispose(); } catch (_) { } this.viewer = null; }
        stage.innerHTML = '';

        const hasShapes = Array.isArray(this.target.mesh.shapes) && this.target.mesh.shapes.length > 0;
        this.showModel = hasShapes;
        this.showSkeleton = !hasShapes || this.tab === 'make';

        this.viewer = mountMeshViewer(stage, this.target.mesh, {
            dynamicBones: true,
            showModel: this.showModel,
            showSkeleton: this.showSkeleton,
            skeletonXray: this.showModel && this.showSkeleton,
            dragAnyBone: () => this.tab === 'make' && this.poseMode === 'move' && !this.makePlaying && Boolean(this.rig),
            onBoneClick: (boneIdx) => {
                if (this.tab !== 'make') return;
                this.selectBone(boneIdx);
            },
            onBoneDragStart: (boneIdx, info) => {
                if (this.tab !== 'make') return;
                if (info?.grab) {
                    this.beginPoseDrag(boneIdx, info);
                    return;
                }
                this.beginContinuousEdit('Drag Joint');
            },
            onBoneDrag: (dx, dy, shiftKey, info) => {
                if (this.tab !== 'make') return;
                if (info?.grab) {
                    this.updatePoseDrag(info);
                    return;
                }
                if (this.selectedBoneIndex < 0) return;
                const d = this.workingPose.get(this.selectedBoneIndex) || { rx: 0, ry: 0, rz: 0, tx: 0, ty: 0, tz: 0 };
                if (shiftKey) {
                    this.setBoneAxis(this.selectedBoneIndex, 'ry', clampAxisVal('ry', d.ry + dx * 0.6), { skipUndo: true });
                } else {
                    this.setBoneAxis(this.selectedBoneIndex, 'rz', clampAxisVal('rz', d.rz + dx * 0.6), { skipUndo: true });
                    this.setBoneAxis(this.selectedBoneIndex, 'rx', clampAxisVal('rx', d.rx + dy * 0.6), { skipUndo: true });
                }
                this.syncPoseSlidersOnly();
            },
            onBoneDragEnd: () => {
                if (this.tab !== 'make') return;
                if (this._poseDrag) {
                    this.endPoseDrag();
                    return;
                }
                this.endContinuousEdit();
            }
        });
        stage.addEventListener('pointerup', () => this.scheduleFilmstrip());

        if (this.tab === 'make') {
            if (this.keyframes.length === 0) this.initDefaultKeyframes();
            else this.goToFrame(this.makeFrame, { skipPanelSync: true });
        } else {
            this.restoreReplacePreview();
        }
        this.updateStageBadge();
    }

    updateStageBadge() {
        const badge = this.page?.querySelector('#anim-stage-badge');
        if (!badge || !this.target) return;
        if (this.tab === 'make') {
            const totalF = this.getTotalFrames();
            if (this.makePlaying) {
                const spd = this.makePlaybackSpeed !== 1 ? ` · ${this.makePlaybackSpeed}×` : '';
                badge.textContent = tr('anim_studio_badge_playing_custom', 'Playing ({0} / {1} · {2}{3})', `F${this.makeFrame}`, totalF, fmtSec(this.makeDuration), spd);
            } else {
                const kf = this.getKeyframeAtFrame(this.makeFrame);
                const tag = this.workingDirty ? ' · Unsaved' : (kf ? ' · Keyframe' : ' · In-Between');
                badge.textContent = `Frame ${this.makeFrame} / ${totalF} (${fmtSec(this.makeFrame / this.makeFps)})${tag}`;
            }
        } else if (this.replaceKind === 'tweak') {
            badge.textContent = tr('anim_studio_badge_tweak', 'Previewing Quick Tweaks ({0}×)', this.tweak.speed.toFixed(2));
        } else if (this.sourceInfo) {
            badge.textContent = tr('anim_studio_badge_replacement', 'Previewing: {0}', this.sourceInfo.sourceName);
        } else {
            badge.textContent = tr('anim_studio_badge_original', 'Original: {0}', this.target.friendlyName);
        }
    }

    syncStudioPanel() {
        const body = this.page?.querySelector('#anim-controls-body');
        if (!body || !this.target) return;
        const prevBodyScroll = body.scrollTop;
        const prevSwapScroll = body.querySelector('#anim-swap-list')?.scrollTop || 0;
        if (this.tab === 'replace') {
            body.innerHTML = this.renderReplaceTabHtml();
            this.bindReplaceEvents();
            if (this.replaceKind === 'game' && this.swapEntries.length === 0 && !this.swapLoading) {
                this.requestCatalog('swap', false);
            }
        } else {
            body.innerHTML = this.renderMakeTabHtml();
            this.bindMakeEvents();
        }
        body.scrollTop = prevBodyScroll;
        const nextSwapList = body.querySelector('#anim-swap-list');
        if (nextSwapList) nextSwapList.scrollTop = prevSwapScroll;
        this.updateStageBadge();
        this.syncTransportUi();
        if (window.lucide) window.lucide.createIcons();
    }

    // =========================================================================
    // REPLACE TAB
    // =========================================================================

    renderReplaceTabHtml() {
        return `
            <div class="anim-replace-pane">
                <div class="interface-tabs anim-replace-kinds" role="tablist">
                    ${[
                        ['game', 'gamepad-2', tr('anim_studio_swap_game', 'Swap with Game')],
                        ['file', 'file-up', tr('anim_studio_import_file', 'Import File')],
                        ['tweak', 'sliders-horizontal', tr('anim_studio_quick_tweak', 'Quick Tweak')]
                    ].map(([kind, icon, label]) => `
                        <button type="button" class="interface-tab${this.replaceKind === kind ? ' active' : ''}" data-replace-kind="${kind}" role="tab" aria-selected="${this.replaceKind === kind}">
                            <i data-lucide="${icon}"></i>
                            <span>${escapeHtml(label)}</span>
                        </button>
                    `).join('')}
                </div>

                ${this.replaceKind === 'game' ? this.renderSwapGameHtml() : ''}
                ${this.replaceKind === 'file' ? this.renderImportFileHtml() : ''}
                ${this.replaceKind === 'tweak' ? this.renderQuickTweakHtml() : ''}

                ${this.replaceKind !== 'tweak' ? `
                    <div class="anim-card anim-mini-tweaks">
                        <div class="anim-slider-row">
                            <span class="anim-slider-label">${escapeHtml(tr('anim_studio_speed', 'Playback Speed'))}</span>
                            <input type="range" class="tweak-range" id="anim-opt-speed" min="25" max="400" step="5" value="${Math.round(this.tweak.speed * 100)}">
                            <output class="anim-slider-val" id="anim-opt-speed-val">${this.tweak.speed.toFixed(2)}×</output>
                        </div>
                        ${renderSwitch('anim-opt-smooth-loop', tr('anim_studio_smooth_loop', 'Blend end smoothly back to start (seamless loop)'), this.tweak.smoothLoop)}
                    </div>
                ` : ''}
            </div>
        `;
    }

    renderSwapGameHtml() {
        const listHtml = this.swapLoading
            ? `<div class="anim-empty-state">${escapeHtml(tr('preview_loading', 'Loading...'))}</div>`
            : this.swapEntries.length === 0
                ? `<div class="anim-empty-state">${escapeHtml(tr('anim_studio_no_matches', 'No animations found.'))}</div>`
                : this.swapEntries.map((e, i) => `
                    <button type="button" class="anim-swap-row${this.swapSelectedPath === e.path ? ' active' : ''}" data-swap-idx="${i}">
                        <span class="anim-swap-name">${escapeHtml(e.friendlyName)}</span>
                        <span class="anim-swap-meta">${escapeHtml(this.swapAllActors ? e.actorLabel : e.category)}</span>
                    </button>
                `).join('');
        return `
            <div class="anim-card anim-swap-card">
                <div class="anim-card-hint">${escapeHtml(tr('anim_studio_swap_hint', 'Click any animation below to preview it live on this character - no exporting or converting needed.'))}</div>
                <div class="search-box anim-search-box">
                    <i data-lucide="search"></i>
                    <input type="text" id="anim-swap-search" placeholder="${escapeAttr(tr('anim_studio_swap_search', 'Search animations...'))}" value="${escapeAttr(this.swapSearch)}" autocomplete="off" spellcheck="false">
                    <button type="button" class="search-clear" id="anim-swap-search-clear" title="${escapeAttr(tr('clear_search', 'Clear search'))}" aria-label="${escapeAttr(tr('clear_search', 'Clear search'))}">
                        <i data-lucide="x"></i>
                    </button>
                </div>
                ${renderSwitch('anim-swap-all-actors', tr('anim_studio_swap_all_actors', 'Show animations from other creatures/actors (auto-retarget)'), this.swapAllActors)}
                <div class="anim-swap-list" id="anim-swap-list">${listHtml}</div>
                ${this.renderSourceFeedbackHtml('game')}
            </div>
        `;
    }

    renderImportFileHtml() {
        const formats = ['.hkx', '.glb', '.gltf', '.bvh', '.ueanim', '.f76anim.json'];
        return `
            <div class="anim-card anim-import-card">
                <div class="anim-import-row" id="anim-drop-zone">
                    <div class="anim-import-icon"><i data-lucide="file-up"></i></div>
                    <div class="anim-import-text">
                        <div class="anim-import-title">${escapeHtml(tr('anim_studio_drop_title', 'Drop an animation file here'))}</div>
                        <div class="anim-import-formats">${formats.map(f => `<span>${escapeHtml(f)}</span>`).join('')}</div>
                    </div>
                    <button type="button" class="btn-secondary anim-import-browse" id="anim-btn-browse-source">
                        <i data-lucide="folder-open"></i>
                        <span>${escapeHtml(tr('anim_studio_browse_file', 'Browse...'))}</span>
                    </button>
                </div>
                ${this.renderSourceFeedbackHtml('file')}
                <div class="anim-card-hint">${escapeHtml(tr('anim_studio_drop_sub', 'Mixamo / Blender: export as .glb. Unreal Engine: export with FModel as .ueanim.'))}</div>
            </div>
        `;
    }

    renderSourceFeedbackHtml(expectedKind) {
        if (this.sourceLoading) {
            return `<div class="anim-source-status">${escapeHtml(tr('anim_studio_converting_preview', 'Reading & retargeting animation...'))}</div>`;
        }
        if (this.sourceError) {
            return `<div class="anim-source-status anim-source-status--error">${escapeHtml(this.sourceError)}</div>`;
        }
        if (this.sourceInfo && this.sourceInfo.sourceKind === expectedKind) {
            return `
                <div class="anim-source-status anim-source-status--ok">
                    <strong>${escapeHtml(this.sourceInfo.sourceName)}</strong>
                    <span>${escapeHtml(`${this.sourceInfo.sourceFormat} · ${fmtSec(this.sourceInfo.duration)} · ${this.sourceInfo.matchedBones} bones matched`)}</span>
                </div>
            `;
        }
        return '';
    }

    renderQuickTweakHtml() {
        return `
            <div class="anim-card anim-tweak-card">
                <div class="anim-card-hint">${escapeHtml(tr('anim_studio_tweak_hint', 'Keep the original animation and adjust its speed, play it backwards, or freeze it into a still pose.'))}</div>
                <div class="anim-slider-row">
                    <span class="anim-slider-label">${escapeHtml(tr('anim_studio_speed', 'Playback Speed'))}</span>
                    <input type="range" class="tweak-range" id="anim-tweak-speed" min="25" max="400" step="5" value="${Math.round(this.tweak.speed * 100)}" ${this.tweak.freeze ? 'disabled' : ''}>
                    <output class="anim-slider-val" id="anim-tweak-speed-val">${this.tweak.speed.toFixed(2)}×</output>
                </div>
                <div class="interface-tabs anim-seg-tabs">
                    ${[0.5, 0.75, 1, 1.5, 2, 3].map(s => `
                        <button type="button" class="interface-tab${Math.abs(this.tweak.speed - s) < 0.01 ? ' active' : ''}" data-speed-preset="${s}" ${this.tweak.freeze ? 'disabled' : ''}>${s}×</button>
                    `).join('')}
                </div>
                ${renderSwitch('anim-tweak-reverse', tr('anim_studio_reverse', 'Play animation backwards (Reverse)'), this.tweak.reverse, this.tweak.freeze)}
                ${renderSwitch('anim-tweak-freeze', tr('anim_studio_freeze', 'Freeze into a single still pose'), this.tweak.freeze)}
                <div class="anim-slider-row" ${this.tweak.freeze ? '' : 'hidden'} id="anim-freeze-frame-row">
                    <span class="anim-slider-label">${escapeHtml(tr('anim_studio_freeze_at', 'Pose Frame'))}</span>
                    <input type="range" class="tweak-range" id="anim-tweak-freeze-frac" min="0" max="100" step="1" value="${Math.round(this.tweak.freezeFraction * 100)}">
                    <output class="anim-slider-val" id="anim-tweak-freeze-val">${Math.round(this.tweak.freezeFraction * 100)}%</output>
                </div>
                ${renderSwitch('anim-tweak-loop', tr('anim_studio_smooth_loop', 'Blend end smoothly back to start (seamless loop)'), this.tweak.smoothLoop, this.tweak.freeze)}
            </div>
        `;
    }

    bindReplaceEvents() {
        const body = this.page?.querySelector('#anim-controls-body');
        if (!body) return;

        body.querySelectorAll('[data-replace-kind]').forEach(btn => {
            btn.addEventListener('click', () => {
                this.replaceKind = btn.dataset.replaceKind;
                this.syncStudioPanel();
                if (this.replaceKind === 'tweak') this.requestTweakPreview(false);
                else this.restoreReplacePreview();
                this.renderToolbarActions();
            });
        });

        const swapSearchInput = body.querySelector('#anim-swap-search');
        const swapSearchClear = body.querySelector('#anim-swap-search-clear');
        swapSearchInput?.addEventListener('input', (e) => {
            this.swapSearch = e.target.value;
            clearTimeout(this._swapTimer);
            this._swapTimer = setTimeout(() => this.requestCatalog('swap', false), 140);
        });
        swapSearchClear?.addEventListener('click', () => {
            if (!swapSearchInput) return;
            const hadValue = Boolean(swapSearchInput.value || this.swapSearch);
            swapSearchInput.value = '';
            this.swapSearch = '';
            clearTimeout(this._swapTimer);
            if (hadValue) this.requestCatalog('swap', false);
            swapSearchInput.focus();
        });

        body.querySelector('#anim-swap-all-actors')?.addEventListener('change', (e) => {
            this.swapAllActors = e.target.checked;
            this.requestCatalog('swap', false);
        });

        body.querySelector('#anim-swap-list')?.addEventListener('click', (e) => {
            const row = e.target.closest('[data-swap-idx]');
            if (!row) return;
            const entry = this.swapEntries[Number(row.dataset.swapIdx)];
            if (!entry) return;
            this.swapSelectedPath = entry.path;
            body.querySelectorAll('.anim-swap-row').forEach(r => r.classList.toggle('active', r === row));
            this.sourceLoading = true;
            this.sourceError = '';
            this.sourceRequestId = ++this.requestId;
            this.syncStudioPanel();
            this.post({
                type: 'ANIM_STUDIO_LOAD_GAME_SOURCE',
                requestId: this.sourceRequestId,
                archive: entry.archive,
                path: entry.path
            });
        });

        body.querySelector('#anim-btn-browse-source')?.addEventListener('click', () => {
            this.sourceRequestId = ++this.requestId;
            this.post({ type: 'ANIM_STUDIO_PICK_SOURCE', requestId: this.sourceRequestId });
        });

        const dropZone = body.querySelector('#anim-drop-zone');
        if (dropZone) {
            dropZone.addEventListener('click', (e) => {
                if (e.target.closest('button')) return;
                this.sourceRequestId = ++this.requestId;
                this.post({ type: 'ANIM_STUDIO_PICK_SOURCE', requestId: this.sourceRequestId });
            });
        }

        const bindOptSpeed = (sel, valSel, useSource) => {
            const slider = body.querySelector(sel);
            const out = body.querySelector(valSel);
            slider?.addEventListener('input', (e) => {
                this.tweak.speed = Number(e.target.value) / 100;
                if (out) out.textContent = `${this.tweak.speed.toFixed(2)}×`;
                this.scheduleTweakPreview(useSource);
            });
        };
        bindOptSpeed('#anim-opt-speed', '#anim-opt-speed-val', true);
        bindOptSpeed('#anim-tweak-speed', '#anim-tweak-speed-val', false);

        body.querySelectorAll('[data-speed-preset]').forEach(btn => {
            btn.addEventListener('click', () => {
                this.tweak.speed = Number(btn.dataset.speedPreset);
                this.syncStudioPanel();
                this.requestTweakPreview(false);
            });
        });

        body.querySelector('#anim-opt-smooth-loop')?.addEventListener('change', (e) => {
            this.tweak.smoothLoop = e.target.checked;
            if (this.sourceInfo) this.scheduleTweakPreview(true);
        });
        body.querySelector('#anim-tweak-reverse')?.addEventListener('change', (e) => {
            this.tweak.reverse = e.target.checked;
            this.requestTweakPreview(false);
        });
        body.querySelector('#anim-tweak-freeze')?.addEventListener('change', (e) => {
            this.tweak.freeze = e.target.checked;
            this.syncStudioPanel();
            this.requestTweakPreview(false);
        });
        body.querySelector('#anim-tweak-freeze-frac')?.addEventListener('input', (e) => {
            this.tweak.freezeFraction = Number(e.target.value) / 100;
            const out = body.querySelector('#anim-tweak-freeze-val');
            if (out) out.textContent = `${e.target.value}%`;
            this.scheduleTweakPreview(false);
        });
        body.querySelector('#anim-tweak-loop')?.addEventListener('change', (e) => {
            this.tweak.smoothLoop = e.target.checked;
            this.requestTweakPreview(false);
        });
    }

    scheduleTweakPreview(useLoadedSource) {
        clearTimeout(this._tweakTimer);
        this._tweakTimer = setTimeout(() => this.requestTweakPreview(useLoadedSource), 120);
    }

    requestTweakPreview(useLoadedSource) {
        if (!this.target) return;
        if (useLoadedSource && !this.sourceInfo) return;
        this.tweakRequestId = ++this.requestId;
        this.post({
            type: 'ANIM_STUDIO_PREVIEW_TWEAK',
            requestId: this.tweakRequestId,
            useLoadedSource,
            speed: this.tweak.speed,
            reverse: this.tweak.reverse,
            freeze: this.tweak.freeze,
            freezeFraction: this.tweak.freezeFraction,
            smoothLoop: this.tweak.smoothLoop
        });
    }

    restoreReplacePreview() {
        if (!this.viewer || !this.target?.mesh?.animation) return;
        const anim = (this.replaceKind !== 'tweak' && this.sourceInfo?.animation)
            ? this.sourceInfo.animation
            : this.target.mesh.animation;
        this.viewer.setAnimationData(anim);
        this.viewer.play();
        this.startPreviewLoop();
        this.updateStageBadge();
    }

    // =========================================================================
    // MAKE ANIMATION TAB (Frame-by-Frame Timeline, Undo/Redo, Keyframing, Posing)
    // =========================================================================

    getTotalFrames() {
        return Math.max(1, Math.round(this.makeDuration * this.makeFps));
    }

    getKeyframeAtFrame(frame) {
        const f = Math.round(Number(frame) || 0);
        return this.keyframes.find(k => Math.round(k.frame) === f) || null;
    }

    sortKeyframes() {
        this.keyframes.sort((a, b) => a.frame - b.frame);
        this.keyframes.forEach(k => {
            k.frame = Math.max(0, Math.min(this.getTotalFrames(), Math.round(k.frame)));
            k.time = k.frame / this.makeFps;
            if (!k.easing) k.easing = 'smooth';
        });
    }

    initDefaultKeyframes() {
        this.makeDuration = 2.0;
        this.makeFps = MAKE_FPS;
        this.makeFrame = 0;
        this.makeTime = 0;
        this.makeSmoothLoop = true;
        this.keyframes = [
            { id: Date.now() + Math.random(), frame: 0, time: 0.0, easing: 'smooth', bones: new Map() },
            { id: Date.now() + Math.random() + 1, frame: 30, time: 1.0, easing: 'smooth', bones: new Map() }
        ];
        this.workingPose = new Map();
        this.workingDirty = false;
        this.undoStack = [];
        this.redoStack = [];
        this._pendingUndo = null;
        this.selectedKfIndex = 0;
        const parts = this.target?.bodyParts || [];
        if (!this.selectedPartId && parts.length > 0) {
            this.selectedPartId = parts[0].id;
            this.selectedBoneIndex = parts[0].primaryBone;
        }
        this.goToFrame(0, { skipPanelSync: true });
    }

    captureSnapshot() {
        return {
            makeDuration: this.makeDuration,
            makeSmoothLoop: this.makeSmoothLoop,
            makeFrame: this.makeFrame,
            useRestPoseBase: this.useRestPoseBase,
            workingDirty: this.workingDirty,
            workingPose: cloneBoneMap(this.workingPose),
            keyframes: this.keyframes.map(k => ({
                id: k.id,
                frame: k.frame,
                time: k.time,
                easing: k.easing || 'smooth',
                bones: cloneBoneMap(k.bones)
            }))
        };
    }

    restoreSnapshot(snap) {
        if (!snap) return;
        this.makePlaying = false;
        this.stopMakeLoop();
        this.makeDuration = snap.makeDuration;
        this.makeSmoothLoop = snap.makeSmoothLoop;
        this.makeFrame = Math.max(0, Math.min(this.getTotalFrames(), snap.makeFrame));
        this.makeTime = this.makeFrame / this.makeFps;
        this.useRestPoseBase = Boolean(snap.useRestPoseBase);
        this.workingDirty = Boolean(snap.workingDirty);
        this.workingPose = cloneBoneMap(snap.workingPose);
        this.keyframes = snap.keyframes.map(k => ({
            id: k.id,
            frame: k.frame,
            time: k.frame / this.makeFps,
            easing: k.easing || 'smooth',
            bones: cloneBoneMap(k.bones)
        }));
        this.sortKeyframes();
        this.renderCurrentMakePose();
        this.updateOnionSkin();
        this.syncStudioPanel();
        this.renderToolbarActions();
    }

    pushUndo(label) {
        this.undoStack.push({ label: label || 'Edit', snapshot: this.captureSnapshot() });
        if (this.undoStack.length > MAX_UNDO_STEPS) this.undoStack.shift();
        this.redoStack = [];
    }

    beginContinuousEdit(label) {
        if (this._pendingUndo) return;
        this._pendingUndo = { label: label || 'Edit', snapshot: this.captureSnapshot(), dirty: false };
    }

    endContinuousEdit() {
        if (!this._pendingUndo) return;
        const pending = this._pendingUndo;
        this._pendingUndo = null;
        if (pending.dirty) {
            this.undoStack.push({ label: pending.label, snapshot: pending.snapshot });
            if (this.undoStack.length > MAX_UNDO_STEPS) this.undoStack.shift();
            this.redoStack = [];
            this.syncUndoRedoButtons();
        }
    }

    undo() {
        if (this.tab !== 'make' || this.undoStack.length === 0) return;
        this.endContinuousEdit();
        const entry = this.undoStack.pop();
        this.redoStack.push({ label: entry.label, snapshot: this.captureSnapshot() });
        this.restoreSnapshot(entry.snapshot);
    }

    redo() {
        if (this.tab !== 'make' || this.redoStack.length === 0) return;
        this.endContinuousEdit();
        const entry = this.redoStack.pop();
        this.undoStack.push({ label: entry.label, snapshot: this.captureSnapshot() });
        this.restoreSnapshot(entry.snapshot);
    }

    syncUndoRedoButtons() {
        const undoBtn = this.page?.querySelector('#anim-btn-undo');
        const redoBtn = this.page?.querySelector('#anim-btn-redo');
        const lastUndo = this.undoStack[this.undoStack.length - 1];
        const lastRedo = this.redoStack[this.redoStack.length - 1];
        if (undoBtn) {
            undoBtn.disabled = !lastUndo;
            undoBtn.title = lastUndo ? `Undo: ${lastUndo.label} (Ctrl+Z)` : 'Undo (Ctrl+Z)';
        }
        if (redoBtn) {
            redoBtn.disabled = !lastRedo;
            redoBtn.title = lastRedo ? `Redo: ${lastRedo.label} (Ctrl+Y)` : 'Redo (Ctrl+Y)';
        }
    }

    /** Keyframes around `time` and the eased blend between them, matching playback and export. */
    segmentAtTime(time) {
        if (!this.keyframes.length) return null;
        const kfs = this.keyframes.slice().sort((a, b) => a.time - b.time);
        if (this.makeSmoothLoop && kfs.length >= 2 && kfs[kfs.length - 1].time < this.makeDuration - 0.02) {
            kfs.push({ time: this.makeDuration, easing: kfs[kfs.length - 1].easing || 'smooth', bones: kfs[0].bones });
        }
        let i0 = 0, i1 = 0, u = 0;
        if (time <= kfs[0].time) {
            i0 = i1 = 0;
        } else if (time >= kfs[kfs.length - 1].time) {
            i0 = i1 = kfs.length - 1;
        } else {
            for (let k = 0; k < kfs.length - 1; k++) {
                if (time >= kfs[k].time && time <= kfs[k + 1].time) {
                    i0 = k;
                    i1 = k + 1;
                    const span = kfs[i1].time - kfs[i0].time;
                    const raw = span > 1e-5 ? (time - kfs[i0].time) / span : 0;
                    u = applyEasing(raw, kfs[i0].easing);
                    break;
                }
            }
        }
        return { m0: kfs[i0].bones, m1: kfs[i1].bones, u };
    }

    sampleInterpolatedPoseAtTime(time) {
        const seg = this.segmentAtTime(time);
        if (!seg) return new Map();
        return seg.m0 === seg.m1 || seg.u <= 0 ? cloneBoneMap(seg.m0) : blendPoses(seg.m0, seg.m1, seg.u);
    }

    goToFrame(frame, { skipPanelSync = false } = {}) {
        const total = this.getTotalFrames();
        const f = Math.max(0, Math.min(total, Math.round(Number(frame) || 0)));
        this.makePlaying = false;
        this.stopMakeLoop();
        this.viewer?.pause();
        this.stopPreviewLoop();
        this.makeFrame = f;
        this.makeTime = f / this.makeFps;
        const exactKf = this.getKeyframeAtFrame(f);
        this.workingPose = exactKf
            ? cloneBoneMap(exactKf.bones)
            : this.sampleInterpolatedPoseAtTime(this.makeTime);
        this.workingDirty = false;
        this.viewer?.setSelectedBone(this.selectedBoneIndex);
        this.renderCurrentMakePose();
        this.updateOnionSkin();
        this.syncTransportUi();
        this.updateStageBadge();
        this.syncFilmstripCurrent();
        if (!skipPanelSync) {
            this.syncStudioPanel();
        }
    }

    stepFrame(delta) {
        const total = this.getTotalFrames();
        let next = this.makeFrame + delta;
        if (next < 0) next = this.makeLooping ? total : 0;
        if (next > total) next = this.makeLooping ? 0 : total;
        this.goToFrame(next);
    }

    jumpToAdjacentKeyframe(dir) {
        this.sortKeyframes();
        if (!this.keyframes.length) return;
        if (dir < 0) {
            const prev = [...this.keyframes].reverse().find(k => k.frame < this.makeFrame);
            this.goToFrame(prev ? prev.frame : this.keyframes[this.keyframes.length - 1].frame);
        } else {
            const next = this.keyframes.find(k => k.frame > this.makeFrame);
            this.goToFrame(next ? next.frame : this.keyframes[0].frame);
        }
    }

    commitKeyframeAtCurrentFrame(label = 'Save Keyframe') {
        this.pushUndo(label);
        const existing = this.getKeyframeAtFrame(this.makeFrame);
        if (existing) {
            existing.bones = cloneBoneMap(this.workingPose);
        } else {
            this.keyframes.push({
                id: Date.now() + Math.random(),
                frame: this.makeFrame,
                time: this.makeFrame / this.makeFps,
                easing: 'smooth',
                bones: cloneBoneMap(this.workingPose)
            });
            this.sortKeyframes();
        }
        this.workingDirty = false;
        this.renderCurrentMakePose();
        this.updateOnionSkin();
        this.syncStudioPanel();
        this.renderToolbarActions();
    }

    discardWorkingPose() {
        this.goToFrame(this.makeFrame);
    }

    deleteKeyframeAtCurrentFrame() {
        const idx = this.keyframes.findIndex(k => Math.round(k.frame) === this.makeFrame);
        if (idx < 0 || this.keyframes.length <= 1) return;
        this.pushUndo(`Delete Keyframe F${this.makeFrame}`);
        this.keyframes.splice(idx, 1);
        this.goToFrame(this.makeFrame);
        this.renderToolbarActions();
    }

    copyCurrentPose() {
        this.copiedPose = cloneBoneMap(this.workingPose);
        this.statusKind = 'info';
        this.statusNote = tr('anim_studio_pose_copied', 'Copied pose from Frame {0}.', this.makeFrame);
        this.updateHeader();
        this.syncStudioPanel();
    }

    pasteCopiedPose() {
        if (!this.copiedPose) return;
        this.pushUndo(`Paste Pose at F${this.makeFrame}`);
        this.workingPose = cloneBoneMap(this.copiedPose);
        if (this.autoKey) {
            const existing = this.getKeyframeAtFrame(this.makeFrame);
            if (existing) existing.bones = cloneBoneMap(this.workingPose);
            else {
                this.keyframes.push({
                    id: Date.now() + Math.random(),
                    frame: this.makeFrame,
                    time: this.makeFrame / this.makeFps,
                    easing: 'smooth',
                    bones: cloneBoneMap(this.workingPose)
                });
                this.sortKeyframes();
            }
            this.workingDirty = false;
        } else {
            this.workingDirty = true;
        }
        this.renderCurrentMakePose();
        this.updateOnionSkin();
        this.syncStudioPanel();
    }

    flipFullPoseLR() {
        const parts = this.target?.bodyParts || [];
        this.pushUndo('Flip Whole Pose L↔R');
        const next = cloneBoneMap(this.workingPose);
        const handled = new Set();
        for (const p of parts) {
            if (p.mirrorBone >= 0 && !handled.has(p.primaryBone)) {
                const a = this.workingPose.get(p.primaryBone);
                const b = this.workingPose.get(p.mirrorBone);
                handled.add(p.primaryBone);
                handled.add(p.mirrorBone);
                if (b) {
                    next.set(p.primaryBone, { rx: b.rx, ry: -b.ry, rz: -b.rz, tx: -b.tx, ty: b.ty, tz: b.tz });
                } else {
                    next.delete(p.primaryBone);
                }
                if (a) {
                    next.set(p.mirrorBone, { rx: a.rx, ry: -a.ry, rz: -a.rz, tx: -a.tx, ty: a.ty, tz: a.tz });
                } else {
                    next.delete(p.mirrorBone);
                }
            }
        }
        // Also flip center/spine yaw & roll for natural symmetry
        for (const p of parts) {
            if (p.mirrorBone < 0 && !handled.has(p.primaryBone)) {
                const c = this.workingPose.get(p.primaryBone);
                if (c) {
                    next.set(p.primaryBone, { rx: c.rx, ry: -c.ry, rz: -c.rz, tx: -c.tx, ty: c.ty, tz: c.tz });
                }
            }
        }
        this.workingPose = next;
        this.applyWorkingPoseToCurrentFrame();
    }

    applyWorkingPoseToCurrentFrame() {
        if (this.autoKey) {
            const existing = this.getKeyframeAtFrame(this.makeFrame);
            if (existing) existing.bones = cloneBoneMap(this.workingPose);
            else {
                this.keyframes.push({
                    id: Date.now() + Math.random(),
                    frame: this.makeFrame,
                    time: this.makeFrame / this.makeFps,
                    easing: 'smooth',
                    bones: cloneBoneMap(this.workingPose)
                });
                this.sortKeyframes();
            }
            this.workingDirty = false;
        } else {
            this.workingDirty = true;
        }
        this.renderCurrentMakePose();
        this.updateOnionSkin();
        this.syncStudioPanel();
    }

    renderMakeTabHtml() {
        const parts = this.target.bodyParts || [];
        const totalFrames = this.getTotalFrames();
        const exactKf = this.getKeyframeAtFrame(this.makeFrame);
        const activePart = parts.find(p => p.id === this.selectedPartId) || null;
        const boneIdx = this.selectedBoneIndex;
        const boneName = this.target.skeleton.names[boneIdx] || `Bone ${boneIdx}`;
        const delta = this.workingPose.get(boneIdx) || { rx: 0, ry: 0, rz: 0, tx: 0, ty: 0, tz: 0 };
        const canMove = activePart ? activePart.allowMove : (boneIdx <= 2);
        const canMirror = Boolean(activePart && activePart.mirrorBone >= 0);
        const lastUndo = this.undoStack[this.undoStack.length - 1];
        const lastRedo = this.redoStack[this.redoStack.length - 1];
        const playheadPct = totalFrames > 0 ? (this.makeFrame / totalFrames) * 100 : 0;

        // Ruler ticks (aim for ~6-9 readable markers)
        const stepCandidates = [5, 10, 15, 30, 60];
        const tickStep = stepCandidates.find(s => totalFrames / s <= 10) || 60;
        const ticks = [];
        for (let f = 0; f <= totalFrames; f += tickStep) {
            ticks.push({ frame: f, pct: (f / totalFrames) * 100 });
        }
        if (ticks.length && ticks[ticks.length - 1].frame !== totalFrames) {
            ticks.push({ frame: totalFrames, pct: 100 });
        }

        const currentEasing = exactKf?.easing || 'smooth';

        return `
            <div class="anim-make-pane">
                <div class="anim-card anim-timeline-card">
                    <div class="anim-section-head anim-timeline-top">
                        <div class="anim-kf-actions">
                            <button type="button" class="bundle-text-btn" id="anim-btn-undo" ${lastUndo ? '' : 'disabled'} title="${escapeAttr(lastUndo ? `Undo: ${lastUndo.label} (Ctrl+Z)` : 'Undo (Ctrl+Z)')}">
                                <i data-lucide="undo-2"></i><span>${escapeHtml(tr('anim_studio_undo', 'Undo'))}</span>
                            </button>
                            <button type="button" class="bundle-text-btn" id="anim-btn-redo" ${lastRedo ? '' : 'disabled'} title="${escapeAttr(lastRedo ? `Redo: ${lastRedo.label} (Ctrl+Y)` : 'Redo (Ctrl+Y)')}">
                                <i data-lucide="redo-2"></i><span>${escapeHtml(tr('anim_studio_redo', 'Redo'))}</span>
                            </button>
                            <span class="anim-head-sep"></span>
                            <button type="button" class="bundle-text-btn${this.autoKey ? ' ba2-preview-mesh-tool--on' : ''}" id="anim-toggle-autokey" title="When ON, moving a bone automatically saves a keyframe on the current frame. Turn OFF to pose freely and click Save Keyframe when ready.">
                                <i data-lucide="key-round"></i><span>${escapeHtml(tr('anim_studio_autokey', 'Auto-Key'))}</span>
                            </button>
                            <button type="button" class="bundle-text-btn${this.workingDirty ? ' anim-btn-save-dirty' : ''}" id="anim-kf-save" title="Save current pose as a keyframe at Frame ${this.makeFrame} (K)">
                                <i data-lucide="diamond-plus"></i><span>${escapeHtml(this.workingDirty ? tr('anim_studio_save_key_unsaved', 'Save Keyframe*') : (exactKf ? tr('anim_studio_update_key', 'Key Pose') : tr('anim_studio_set_key', 'Set Keyframe')))}</span>
                            </button>
                            ${this.workingDirty ? `
                                <button type="button" class="bundle-text-btn" id="anim-kf-discard" title="Discard unsaved pose edits on this frame">
                                    <i data-lucide="x"></i>
                                </button>` : ''}
                            <button type="button" class="bundle-text-btn" id="anim-kf-del" ${(!exactKf || this.keyframes.length <= 1) ? 'disabled' : ''} title="Delete keyframe at Frame ${this.makeFrame} (Del)">
                                <i data-lucide="trash-2"></i>
                            </button>
                        </div>
                        <div class="anim-kf-actions">
                            <button type="button" class="bundle-text-btn" id="anim-btn-load-proj" title="${escapeAttr(tr('anim_studio_load_proj', 'Load Project'))}">
                                <i data-lucide="folder-open"></i><span>${escapeHtml(tr('anim_studio_load', 'Load'))}</span>
                            </button>
                            <button type="button" class="bundle-text-btn" id="anim-btn-save-proj" title="${escapeAttr(tr('anim_studio_save_proj', 'Save Project'))}">
                                <i data-lucide="save"></i><span>${escapeHtml(tr('anim_studio_save', 'Save'))}</span>
                            </button>
                        </div>
                    </div>

                    <div class="anim-frame-stepper">
                        <div class="anim-stepper-group">
                            <button type="button" class="bundle-text-btn anim-step-btn" id="anim-step-first" title="First Frame (Home)"><i data-lucide="skip-back"></i></button>
                            <button type="button" class="bundle-text-btn anim-step-btn" id="anim-step-prev-kf" title="Previous Keyframe ([)"><i data-lucide="chevrons-left"></i></button>
                            <button type="button" class="bundle-text-btn anim-step-btn" id="anim-step-prev" title="Previous Frame (, or ←)"><i data-lucide="chevron-left"></i></button>
                            <div class="anim-frame-readout" title="Current Frame (30 FPS)">
                                <span class="anim-frame-label">${escapeHtml(tr('anim_studio_frame', 'Frame'))}</span>
                                <input type="number" class="anim-frame-input" id="anim-frame-input" min="0" max="${totalFrames}" value="${this.makeFrame}">
                                <span class="anim-frame-total">/ ${totalFrames}</span>
                            </div>
                            <button type="button" class="bundle-text-btn anim-step-btn" id="anim-step-next" title="Next Frame (. or →)"><i data-lucide="chevron-right"></i></button>
                            <button type="button" class="bundle-text-btn anim-step-btn" id="anim-step-next-kf" title="Next Keyframe (])"><i data-lucide="chevrons-right"></i></button>
                            <button type="button" class="bundle-text-btn anim-step-btn" id="anim-step-last" title="Last Frame (End)"><i data-lucide="skip-forward"></i></button>
                        </div>
                        <div class="interface-tabs anim-seg-tabs" title="Preview Playback Speed">
                            ${[0.25, 0.5, 1, 2].map(spd => `
                                <button type="button" class="interface-tab${Math.abs(this.makePlaybackSpeed - spd) < 0.01 ? ' active' : ''}" data-make-speed="${spd}">${spd}×</button>
                            `).join('')}
                        </div>
                    </div>

                    <div class="anim-dopesheet" id="anim-dopesheet">
                        <div class="anim-ruler-ticks">
                            ${ticks.map(t => `<span class="anim-ruler-tick" style="left:${t.pct.toFixed(2)}%">${t.frame}</span>`).join('')}
                        </div>
                        <div class="anim-track-lane" id="anim-track-lane">
                            <div class="anim-playhead" id="anim-playhead" style="left:${playheadPct.toFixed(2)}%"></div>
                            ${this.keyframes.map((k, idx) => {
                                const pct = totalFrames > 0 ? (k.frame / totalFrames) * 100 : 0;
                                const isActive = Math.round(k.frame) === this.makeFrame;
                                return `
                                    <button type="button" class="anim-kf-diamond${isActive ? ' active' : ''}" data-kf-idx="${idx}" data-kf-frame="${k.frame}" style="left:${pct.toFixed(2)}%" title="Keyframe at Frame ${k.frame} (${fmtSec(k.time)}) · ${k.easing || 'smooth'} · Drag to retime"></button>
                                `;
                            }).join('')}
                        </div>
                    </div>

                    <div class="anim-timeline-settings">
                        <div class="anim-timeline-row">
                            <label class="anim-inline-field">
                                <span>${escapeHtml(tr('anim_studio_easing', 'Easing'))}</span>
                                <select class="tweak-select anim-easing-select" id="anim-kf-easing" ${exactKf ? '' : 'disabled'} title="Transition curve leaving this keyframe">
                                    ${EASING_OPTIONS.map(opt => `<option value="${opt.id}" ${currentEasing === opt.id ? 'selected' : ''}>${escapeHtml(opt.label)}</option>`).join('')}
                                </select>
                            </label>
                            <div class="anim-slider-row anim-slider-row--compact anim-dur-inline">
                                <span class="anim-slider-label">${escapeHtml(tr('anim_studio_clip_length', 'Length'))}</span>
                                <input type="range" class="tweak-range" id="anim-make-dur" min="5" max="120" step="1" value="${Math.round(this.makeDuration * 10)}">
                                <output class="anim-slider-val" id="anim-make-dur-val">${this.makeDuration.toFixed(1)}s (${totalFrames}f)</output>
                            </div>
                        </div>
                        <div class="anim-switches-inline">
                            ${renderSwitch('anim-make-loop', tr('anim_studio_loop_back', 'Loop smoothly'), this.makeSmoothLoop)}
                            ${renderSwitch('anim-make-rest-base', tr('anim_studio_rest_base', 'Start from T/A rest pose'), this.useRestPoseBase)}
                        </div>
                    </div>
                </div>

                ${this.rig ? `
                <div class="anim-card anim-pose-check" id="anim-pose-check">${this.renderPoseCheckInnerHtml()}</div>
                ${this.renderLibraryCardHtml()}
                ` : ''}

                <div class="anim-card anim-pose-card">
                    <div class="anim-section-head">
                        <span class="anim-card-title">${escapeHtml(tr('anim_studio_body_part', 'Body Part'))}: <strong>${escapeHtml(activePart ? activePart.label : boneName)}</strong></span>
                        <div class="anim-kf-actions">
                            <button type="button" class="bundle-text-btn" id="anim-pose-copy" title="Copy full pose (Ctrl+C)"><i data-lucide="copy"></i><span>${escapeHtml(tr('anim_studio_copy_pose', 'Copy'))}</span></button>
                            <button type="button" class="bundle-text-btn" id="anim-pose-paste" ${this.copiedPose ? '' : 'disabled'} title="Paste copied pose (Ctrl+V)"><i data-lucide="clipboard-paste"></i><span>${escapeHtml(tr('anim_studio_paste_pose', 'Paste'))}</span></button>
                            <button type="button" class="bundle-text-btn" id="anim-pose-flip-all" title="Flip entire pose Left ↔ Right"><i data-lucide="flip-horizontal-2"></i><span>${escapeHtml(tr('anim_studio_flip_pose', 'Flip L↔R'))}</span></button>
                            ${canMirror ? `<button type="button" class="bundle-text-btn" id="anim-pose-mirror" title="Mirror selected part to opposite side">${escapeHtml(tr('anim_studio_mirror', 'Mirror Part'))}</button>` : ''}
                            <button type="button" class="bundle-text-btn" id="anim-pose-reset-part">${escapeHtml(tr('anim_studio_reset_part', 'Reset Part'))}</button>
                            <button type="button" class="bundle-text-btn" id="anim-pose-reset-all">${escapeHtml(tr('anim_studio_reset_pose', 'Reset Pose'))}</button>
                        </div>
                    </div>
                    <div class="anim-parts-grid" id="anim-parts-grid">
                        ${parts.map(p => `
                            <button type="button" class="anim-chip-btn${p.id === this.selectedPartId ? ' active' : ''}${this.hasDeltaOnMap(this.workingPose, p.primaryBone) ? ' modified' : ''}" data-part-id="${escapeAttr(p.id)}">
                                ${escapeHtml(p.label)}
                            </button>
                        `).join('')}
                    </div>
                    <div class="anim-sliders-group">
                        ${this.renderAxisSliderRow('rx', tr('anim_studio_axis_pitch', 'Up / Down'), delta.rx, -180, 180, '°')}
                        ${this.renderAxisSliderRow('rz', tr('anim_studio_axis_yaw', 'Left / Right'), delta.rz, -180, 180, '°')}
                        ${this.renderAxisSliderRow('ry', tr('anim_studio_axis_roll', 'Tilt / Twist'), delta.ry, -180, 180, '°')}
                        ${canMove ? `
                            <div class="anim-slider-divider"></div>
                            ${this.renderAxisSliderRow('tz', tr('anim_studio_move_z', 'Hop / Height'), delta.tz, -80, 80, '')}
                            ${this.renderAxisSliderRow('ty', tr('anim_studio_move_y', 'Forward / Back'), delta.ty, -80, 80, '')}
                            ${this.renderAxisSliderRow('tx', tr('anim_studio_move_x', 'Side to Side'), delta.tx, -80, 80, '')}
                        ` : ''}
                    </div>
                    <details class="anim-advanced-bones">
                        <summary>${escapeHtml(tr('anim_studio_all_bones', 'Advanced: Pick any skeleton bone ({0})', this.target.skeleton.names.length))}</summary>
                        <select class="tweak-select" id="anim-all-bones-select">
                            ${this.target.skeleton.names.map((n, i) => `
                                <option value="${i}" ${i === boneIdx ? 'selected' : ''}>${escapeHtml(n || `Bone ${i}`)}${this.hasDeltaOnMap(this.workingPose, i) ? ' ●' : ''}</option>
                            `).join('')}
                        </select>
                    </details>
                </div>
            </div>
        `;
    }

    renderAxisSliderRow(axis, label, value, min, max, unit) {
        const rounded = Math.round(Number(value) || 0);
        return `
            <div class="anim-slider-row">
                <span class="anim-slider-label" title="Double-click slider to reset to 0">${escapeHtml(label)}</span>
                <input type="range" class="tweak-range" data-pose-axis="${axis}" min="${min}" max="${max}" step="1" value="${rounded}" title="Double-click to reset to 0">
                <div class="anim-num-wrap">
                    <input type="number" class="anim-num-input" data-pose-num="${axis}" min="${min}" max="${max}" step="1" value="${rounded}">
                    ${unit ? `<span class="anim-num-unit">${unit}</span>` : ''}
                </div>
            </div>
        `;
    }

    hasDeltaOnMap(map, boneIdx) {
        const d = map?.get(boneIdx);
        if (!d) return false;
        return Math.abs(d.rx) > 0.5 || Math.abs(d.ry) > 0.5 || Math.abs(d.rz) > 0.5
            || Math.abs(d.tx) > 0.5 || Math.abs(d.ty) > 0.5 || Math.abs(d.tz) > 0.5;
    }

    hasDeltaOnBone(kf, boneIdx) {
        return this.hasDeltaOnMap(kf?.bones, boneIdx);
    }

    syncPoseSlidersOnly() {
        const body = this.page?.querySelector('#anim-controls-body');
        if (!body) return;
        const delta = this.workingPose.get(this.selectedBoneIndex) || { rx: 0, ry: 0, rz: 0, tx: 0, ty: 0, tz: 0 };
        for (const axis of ['rx', 'ry', 'rz', 'tx', 'ty', 'tz']) {
            const val = Math.round(delta[axis] || 0);
            const slider = body.querySelector(`[data-pose-axis="${axis}"]`);
            const num = body.querySelector(`[data-pose-num="${axis}"]`);
            if (slider) slider.value = String(val);
            if (num && document.activeElement !== num) num.value = String(val);
        }
        const partBtn = body.querySelector(`[data-part-id="${this.selectedPartId}"]`);
        partBtn?.classList.toggle('modified', this.hasDeltaOnMap(this.workingPose, this.selectedBoneIndex));
    }

    bindMakeEvents() {
        const body = this.page?.querySelector('#anim-controls-body');
        if (!body) return;

        body.querySelector('#anim-btn-undo')?.addEventListener('click', () => this.undo());
        body.querySelector('#anim-btn-redo')?.addEventListener('click', () => this.redo());

        body.querySelector('#anim-toggle-autokey')?.addEventListener('click', () => {
            this.autoKey = !this.autoKey;
            if (this.autoKey && this.workingDirty) {
                this.commitKeyframeAtCurrentFrame('Auto-Key Pose');
            } else {
                this.syncStudioPanel();
            }
        });

        body.querySelector('#anim-kf-save')?.addEventListener('click', () => {
            this.commitKeyframeAtCurrentFrame(`Save Keyframe F${this.makeFrame}`);
        });
        body.querySelector('#anim-kf-discard')?.addEventListener('click', () => this.discardWorkingPose());
        body.querySelector('#anim-kf-del')?.addEventListener('click', () => this.deleteKeyframeAtCurrentFrame());

        body.querySelector('#anim-btn-save-proj')?.addEventListener('click', () => {
            const payload = this.exportProjectObject();
            const suggested = `${(this.target?.friendlyName || 'Custom').replace(/\s+/g, '_')}.f76anim.json`;
            this.post({
                type: 'ANIM_STUDIO_SAVE_PROJECT',
                requestId: ++this.requestId,
                suggestedName: suggested,
                projectJson: JSON.stringify(payload, null, 2)
            });
        });

        body.querySelector('#anim-btn-load-proj')?.addEventListener('click', () => {
            this.projectLoadRequestId = ++this.requestId;
            this.post({ type: 'ANIM_STUDIO_LOAD_PROJECT', requestId: this.projectLoadRequestId });
        });

        // Frame stepping controls
        body.querySelector('#anim-step-first')?.addEventListener('click', () => this.goToFrame(0));
        body.querySelector('#anim-step-prev-kf')?.addEventListener('click', () => this.jumpToAdjacentKeyframe(-1));
        body.querySelector('#anim-step-prev')?.addEventListener('click', () => this.stepFrame(-1));
        body.querySelector('#anim-step-next')?.addEventListener('click', () => this.stepFrame(1));
        body.querySelector('#anim-step-next-kf')?.addEventListener('click', () => this.jumpToAdjacentKeyframe(1));
        body.querySelector('#anim-step-last')?.addEventListener('click', () => this.goToFrame(this.getTotalFrames()));

        body.querySelector('#anim-frame-input')?.addEventListener('change', (e) => {
            this.goToFrame(Number(e.target.value));
        });

        body.querySelectorAll('[data-make-speed]').forEach(btn => {
            btn.addEventListener('click', () => {
                this.makePlaybackSpeed = Number(btn.dataset.makeSpeed) || 1;
                body.querySelectorAll('[data-make-speed]').forEach(b => b.classList.toggle('active', b === btn));
                this.updateStageBadge();
            });
        });

        // Interactive dopesheet timeline scrubbing & keyframe diamond dragging
        const lane = body.querySelector('#anim-track-lane');
        if (lane) {
            const frameFromClientX = (clientX) => {
                const rect = lane.getBoundingClientRect();
                const frac = Math.max(0, Math.min(1, (clientX - rect.left) / Math.max(1, rect.width)));
                return Math.round(frac * this.getTotalFrames());
            };

            lane.addEventListener('pointerdown', (e) => {
                const diamond = e.target.closest('[data-kf-idx]');
                e.preventDefault();
                if (diamond) {
                    const kfIdx = Number(diamond.dataset.kfIdx);
                    const kf = this.keyframes[kfIdx];
                    if (!kf) return;
                    const startX = e.clientX;
                    let dragged = false;
                    this.beginContinuousEdit(`Move Keyframe F${kf.frame}`);

                    const onMove = (mv) => {
                        if (!dragged && Math.abs(mv.clientX - startX) < 4) return;
                        dragged = true;
                        const nextFrame = frameFromClientX(mv.clientX);
                        if (nextFrame !== kf.frame && !this.keyframes.some((other, oi) => oi !== kfIdx && other.frame === nextFrame)) {
                            kf.frame = nextFrame;
                            kf.time = nextFrame / this.makeFps;
                            if (this._pendingUndo) this._pendingUndo.dirty = true;
                            const pct = (nextFrame / this.getTotalFrames()) * 100;
                            diamond.style.left = `${pct.toFixed(2)}%`;
                            this.makeFrame = nextFrame;
                            this.makeTime = kf.time;
                            const ph = lane.querySelector('#anim-playhead');
                            if (ph) ph.style.left = `${pct.toFixed(2)}%`;
                            const fIn = body.querySelector('#anim-frame-input');
                            if (fIn) fIn.value = String(nextFrame);
                            this.renderCurrentMakePose();
                            this.updateOnionSkin();
                            this.syncTransportUi();
                            this.updateStageBadge();
                        }
                    };
                    const onUp = () => {
                        window.removeEventListener('pointermove', onMove);
                        window.removeEventListener('pointerup', onUp);
                        this.endContinuousEdit();
                        this.sortKeyframes();
                        this.goToFrame(kf.frame);
                    };
                    window.addEventListener('pointermove', onMove);
                    window.addEventListener('pointerup', onUp);
                } else {
                    const scrubTo = (clientX) => {
                        const f = frameFromClientX(clientX);
                        if (f !== this.makeFrame) this.goToFrame(f, { skipPanelSync: true });
                        else this.goToFrame(f, { skipPanelSync: true });
                        const ph = lane.querySelector('#anim-playhead');
                        if (ph) ph.style.left = `${((this.makeFrame / this.getTotalFrames()) * 100).toFixed(2)}%`;
                        const fIn = body.querySelector('#anim-frame-input');
                        if (fIn) fIn.value = String(this.makeFrame);
                        this.syncPoseSlidersOnly();
                    };
                    scrubTo(e.clientX);
                    const onMove = (mv) => scrubTo(mv.clientX);
                    const onUp = () => {
                        window.removeEventListener('pointermove', onMove);
                        window.removeEventListener('pointerup', onUp);
                        this.syncStudioPanel();
                    };
                    window.addEventListener('pointermove', onMove);
                    window.addEventListener('pointerup', onUp);
                }
            });
        }

        body.querySelector('#anim-kf-easing')?.addEventListener('change', (e) => {
            const kf = this.getKeyframeAtFrame(this.makeFrame);
            if (!kf) return;
            this.pushUndo(`Easing → ${e.target.value}`);
            kf.easing = e.target.value;
            this.syncStudioPanel();
        });

        const durSlider = body.querySelector('#anim-make-dur');
        durSlider?.addEventListener('pointerdown', () => this.beginContinuousEdit('Change Clip Length'));
        durSlider?.addEventListener('input', (e) => {
            const nextDur = Math.max(0.5, Number(e.target.value) / 10);
            if (this._pendingUndo) this._pendingUndo.dirty = true;
            this.makeDuration = nextDur;
            const total = this.getTotalFrames();
            this.keyframes.forEach(k => {
                if (k.frame > total) {
                    k.frame = total;
                    k.time = total / this.makeFps;
                }
            });
            if (this.makeFrame > total) {
                this.makeFrame = total;
                this.makeTime = total / this.makeFps;
            }
            const out = body.querySelector('#anim-make-dur-val');
            if (out) out.textContent = `${nextDur.toFixed(1)}s (${total}f)`;
            this.syncTransportUi();
        });
        durSlider?.addEventListener('change', () => {
            this.endContinuousEdit();
            this.sortKeyframes();
            this.syncStudioPanel();
        });

        body.querySelector('#anim-make-loop')?.addEventListener('change', (e) => {
            this.pushUndo('Toggle Smooth Loop');
            this.makeSmoothLoop = e.target.checked;
            this.syncStudioPanel();
        });

        body.querySelector('#anim-make-rest-base')?.addEventListener('change', (e) => {
            this.pushUndo('Switch Base Pose');
            this.useRestPoseBase = e.target.checked;
            this.renderCurrentMakePose();
            this.updateOnionSkin();
            this.syncStudioPanel();
        });

        body.querySelector('#anim-parts-grid')?.addEventListener('click', (e) => {
            const btn = e.target.closest('[data-part-id]');
            if (!btn) return;
            const part = (this.target.bodyParts || []).find(p => p.id === btn.dataset.partId);
            if (!part) return;
            this.selectedPartId = part.id;
            this.selectedBoneIndex = part.primaryBone;
            this.viewer?.setSelectedBone(this.selectedBoneIndex);
            this.syncStudioPanel();
        });

        body.querySelector('#anim-all-bones-select')?.addEventListener('change', (e) => {
            this.selectBone(Number(e.target.value));
        });

        const activePartLabel = () => {
            const part = (this.target.bodyParts || []).find(p => p.id === this.selectedPartId);
            return part ? part.label : (this.target.skeleton.names[this.selectedBoneIndex] || 'Bone');
        };

        body.querySelectorAll('[data-pose-axis]').forEach(slider => {
            const axis = slider.dataset.poseAxis;
            slider.addEventListener('pointerdown', () => this.beginContinuousEdit(`Pose ${activePartLabel()}`));
            slider.addEventListener('input', (e) => {
                const val = clampAxisVal(axis, e.target.value);
                const num = body.querySelector(`[data-pose-num="${axis}"]`);
                if (num) num.value = String(Math.round(val));
                this.setBoneAxis(this.selectedBoneIndex, axis, val, { skipUndo: true });
            });
            slider.addEventListener('change', () => {
                this.endContinuousEdit();
                this.syncStudioPanel();
            });
            slider.addEventListener('dblclick', () => {
                this.pushUndo(`Reset ${activePartLabel()} Axis`);
                this.setBoneAxis(this.selectedBoneIndex, axis, 0, { skipUndo: true });
                this.syncStudioPanel();
            });
        });

        body.querySelectorAll('[data-pose-num]').forEach(numInput => {
            const axis = numInput.dataset.poseNum;
            numInput.addEventListener('change', (e) => {
                const val = clampAxisVal(axis, e.target.value);
                e.target.value = String(Math.round(val));
                const slider = body.querySelector(`[data-pose-axis="${axis}"]`);
                if (slider) slider.value = String(Math.round(val));
                this.pushUndo(`Pose ${activePartLabel()}`);
                this.setBoneAxis(this.selectedBoneIndex, axis, val, { skipUndo: true });
                this.syncStudioPanel();
            });
        });

        body.querySelector('#anim-pose-copy')?.addEventListener('click', () => this.copyCurrentPose());
        body.querySelector('#anim-pose-paste')?.addEventListener('click', () => this.pasteCopiedPose());
        body.querySelector('#anim-pose-flip-all')?.addEventListener('click', () => this.flipFullPoseLR());

        body.querySelector('#anim-pose-mirror')?.addEventListener('click', () => {
            const part = (this.target.bodyParts || []).find(p => p.id === this.selectedPartId);
            if (!part || part.mirrorBone < 0) return;
            this.pushUndo(`Mirror ${part.label}`);
            const src = this.workingPose.get(part.primaryBone) || { rx: 0, ry: 0, rz: 0, tx: 0, ty: 0, tz: 0 };
            this.workingPose.set(part.mirrorBone, {
                rx: src.rx, ry: -src.ry, rz: -src.rz,
                tx: -src.tx, ty: src.ty, tz: src.tz
            });
            this.applyWorkingPoseToCurrentFrame();
        });

        body.querySelector('#anim-pose-reset-part')?.addEventListener('click', () => {
            this.pushUndo(`Reset ${activePartLabel()}`);
            this.workingPose.delete(this.selectedBoneIndex);
            this.applyWorkingPoseToCurrentFrame();
        });

        body.querySelector('#anim-pose-reset-all')?.addEventListener('click', () => {
            this.pushUndo('Reset Pose');
            this.workingPose.clear();
            this.applyWorkingPoseToCurrentFrame();
        });

        body.querySelector('#anim-pose-check')?.addEventListener('click', (e) => {
            if (e.target.closest('#anim-pose-fix')) this.fixCurrentPose();
        });
        body.querySelector('#anim-library-grid')?.addEventListener('click', (e) => {
            const btn = e.target.closest('[data-lib-pose]');
            if (btn) this.applyLibrary(btn.dataset.libPose);
        });
        body.querySelector('#anim-hand-side')?.addEventListener('click', (e) => {
            const btn = e.target.closest('[data-hand-side]');
            if (!btn) return;
            this.handSide = btn.dataset.handSide;
            body.querySelectorAll('[data-hand-side]').forEach(b => b.classList.toggle('active', b === btn));
        });
        body.querySelector('#anim-hand-presets')?.addEventListener('click', (e) => {
            const btn = e.target.closest('[data-hand-preset]');
            if (btn) this.applyHand(btn.dataset.handPreset);
        });
    }

    // =========================================================================
    // Beginner posing: drag-to-pose, quick poses, hand presets, pose check
    // =========================================================================

    libraryLabel(id) {
        const labels = {
            relaxed: 'Arms Down', tpose: 'T-Pose', hips: 'Hands on Hips', crossed: 'Arms Crossed',
            point: 'Point', wave: 'Wave', salute: 'Salute', thumbsup: 'Thumbs Up', hooray: 'Hooray',
            handsup: 'Hands Up', flex: 'Flex', shrug: 'Shrug', think: 'Thinking', facepalm: 'Facepalm',
            pray: 'Pray', bow: 'Bow', lookup: 'Look Up', crouch: 'Crouch', wide: 'Wide Stance', kick: 'Kick'
        };
        return tr(`anim_studio_lib_${id}`, labels[id] || id);
    }

    renderLibraryCardHtml() {
        const poses = availableLibraryPoses(this.rig);
        const handSides = ['l', 'r'].filter(s => hasFingers(this.rig, s));
        if (poses.length === 0 && handSides.length === 0) return '';
        if (this.handSide !== 'both' && !handSides.includes(this.handSide)) this.handSide = handSides.length === 2 ? 'both' : (handSides[0] || 'both');
        const handLabels = {
            relax: tr('anim_studio_hand_relax', 'Relaxed'),
            open: tr('anim_studio_hand_open', 'Open'),
            fist: tr('anim_studio_hand_fist', 'Fist'),
            point: tr('anim_studio_hand_point', 'Point'),
            peace: tr('anim_studio_hand_peace', 'Peace'),
            thumbsup: tr('anim_studio_hand_thumbsup', 'Thumbs Up')
        };
        const sideBtn = (id, label) => `<button type="button" class="interface-tab${this.handSide === id ? ' active' : ''}" data-hand-side="${id}">${escapeHtml(label)}</button>`;
        return `
            <div class="anim-card anim-library-card">
                <div class="anim-section-head">
                    <span class="anim-card-title">${escapeHtml(tr('anim_studio_pose_library', 'Quick Poses'))}</span>
                </div>
                <div class="anim-card-hint">${escapeHtml(tr('anim_studio_pose_library_hint', 'Click a pose to put it on this frame, then drag joints to adjust it.'))}</div>
                ${poses.length ? `
                <div class="anim-library-grid" id="anim-library-grid">
                    ${poses.map(p => `
                        <button type="button" class="anim-chip-btn" data-lib-pose="${escapeAttr(p.id)}">${escapeHtml(this.libraryLabel(p.id))}</button>
                    `).join('')}
                </div>` : ''}
                ${handSides.length ? `
                <div class="anim-hands-row">
                    <span class="anim-hands-label">${escapeHtml(tr('anim_studio_hands', 'Hands'))}</span>
                    <div class="interface-tabs anim-seg-tabs" id="anim-hand-side">
                        ${handSides.includes('l') ? sideBtn('l', tr('anim_studio_hand_left', 'Left')) : ''}
                        ${handSides.length === 2 ? sideBtn('both', tr('anim_studio_hand_both', 'Both')) : ''}
                        ${handSides.includes('r') ? sideBtn('r', tr('anim_studio_hand_right', 'Right')) : ''}
                    </div>
                    <div class="anim-hand-presets" id="anim-hand-presets">
                        ${HAND_PRESET_IDS.map(id => `<button type="button" class="anim-chip-btn" data-hand-preset="${id}">${escapeHtml(handLabels[id])}</button>`).join('')}
                    </div>
                </div>` : ''}
            </div>
        `;
    }

    renderPoseCheckInnerHtml() {
        const problems = this.poseProblems || [];
        const head = `<div class="anim-section-head"><span class="anim-card-title">${escapeHtml(tr('anim_studio_pose_check', 'Pose Check'))}</span>`;
        if (problems.length === 0) {
            return `${head}</div><div class="anim-pose-ok"><i data-lucide="circle-check"></i><span>${escapeHtml(tr('anim_studio_pose_ok', 'This pose looks natural.'))}</span></div>`;
        }
        const text = (p) => {
            switch (p.type) {
                case 'backwardBend': return tr('anim_studio_problem_backward', '{0} is bent the wrong way', p.label);
                case 'floor': return tr('anim_studio_problem_floor', 'Feet are sinking into the floor');
                case 'insideBody': return tr('anim_studio_problem_inside', '{0} is inside the body', p.label);
                default: return tr('anim_studio_problem_overturned', '{0} is turned too far', p.label);
            }
        };
        return `${head}
                <button type="button" class="btn-secondary anim-pose-fix-btn" id="anim-pose-fix">
                    <i data-lucide="wrench"></i><span>${escapeHtml(tr('anim_studio_fix_all', 'Fix It'))}</span>
                </button>
            </div>
            <ul class="anim-problem-list">
                ${problems.map(p => `<li><i data-lucide="triangle-alert"></i><span>${escapeHtml(text(p))}</span></li>`).join('')}
            </ul>`;
    }

    /** Re-checks the pose on screen, marks problem joints red and grab handles gold. */
    updatePoseCheck() {
        if (!this.viewer) return;
        if (!this.rig || this.tab !== 'make' || this.makePlaying || this.view !== 'studio') {
            this.viewer.setBoneMarkers([], []);
            return;
        }
        let problems = [];
        try {
            problems = findPoseProblems(this.rig, this.poseBase, this.workingPose);
        } catch (err) {
            console.warn('[AnimStudio] Pose check failed:', err);
        }
        const changed = JSON.stringify(problems) !== JSON.stringify(this.poseProblems || []);
        this.poseProblems = problems;
        this.viewer.setBoneMarkers(this.poseMode === 'move' ? handleBones(this.rig) : [], problems.map(p => p.bone));
        const card = this.page?.querySelector('#anim-pose-check');
        if (card && changed) {
            card.innerHTML = this.renderPoseCheckInnerHtml();
            if (window.lucide) window.lucide.createIcons();
        }
    }

    /** Puts a whole new pose on the current frame (keyframes it when Auto-Key is on). */
    setWorkingPose(next) {
        if (this._pendingUndo) this._pendingUndo.dirty = true;
        this.makePlaying = false;
        this.stopMakeLoop();
        this.workingPose = next;
        if (this.autoKey) {
            const existing = this.getKeyframeAtFrame(this.makeFrame);
            if (existing) {
                existing.bones = cloneBoneMap(this.workingPose);
            } else {
                this.keyframes.push({
                    id: Date.now() + Math.random(),
                    frame: this.makeFrame,
                    time: this.makeFrame / this.makeFps,
                    easing: 'smooth',
                    bones: cloneBoneMap(this.workingPose)
                });
                this.sortKeyframes();
            }
            this.workingDirty = false;
        } else {
            this.workingDirty = true;
            this.page?.querySelector('#anim-kf-save')?.classList.add('anim-btn-save-dirty');
        }
        this.renderCurrentMakePose();
        this.updateOnionSkin();
        this.updateStageBadge();
        this.syncPoseSlidersOnly();
        const body = this.page?.querySelector('#anim-controls-body');
        (this.target?.bodyParts || []).forEach(p => {
            body?.querySelector(`[data-part-id="${p.id}"]`)?.classList.toggle('modified', this.hasDeltaOnMap(this.workingPose, p.primaryBone));
        });
    }

    beginPoseDrag(boneIdx, info) {
        if (!this.rig || !this.viewer) return;
        const drag = describeDrag(this.rig, boneIdx);
        if (!drag) return;
        const anchor = boneWorldPos(this.rig, this.poseBase, this.workingPose, boneIdx);
        const hit = this.viewer.screenToWorldOnPlane(info.clientX, info.clientY, anchor);
        this._poseDrag = {
            drag,
            anchor,
            offset: hit ? [anchor[0] - hit[0], anchor[1] - hit[1], anchor[2] - hit[2]] : [0, 0, 0],
            startPose: cloneBoneMap(this.workingPose)
        };
        this.selectedBoneIndex = boneIdx;
        const part = this.rig.partOfBone.get(boneIdx);
        this.selectedPartId = part && part.primaryBone === boneIdx ? part.id : (part?.id || '');
        this.viewer.setSelectedBone(boneIdx);
        this.beginContinuousEdit(`Drag ${part?.label || this.target.skeleton.names[boneIdx] || 'Joint'}`);
    }

    updatePoseDrag(info) {
        const d = this._poseDrag;
        if (!d || !this.viewer) return;
        const hit = this.viewer.screenToWorldOnPlane(info.clientX, info.clientY, d.anchor);
        if (!hit) return;
        const target = [hit[0] + d.offset[0], hit[1] + d.offset[1], hit[2] + d.offset[2]];
        this.setWorkingPose(applyDrag(this.rig, this.poseBase, d.startPose, d.drag, target, {
            lockFeet: this.lockFeet,
            limits: this.naturalLimits
        }));
    }

    endPoseDrag() {
        this._poseDrag = null;
        this.endContinuousEdit();
        this.syncStudioPanel();
        this.renderToolbarActions();
    }

    applyLibrary(id) {
        if (!this.rig) return;
        this.pushUndo(`Pose: ${this.libraryLabel(id)}`);
        this.setWorkingPose(applyLibraryPose(this.rig, this.poseBase, this.workingPose, id));
        this.syncStudioPanel();
        this.renderToolbarActions();
    }

    applyHand(presetId) {
        if (!this.rig) return;
        this.pushUndo(`Hands: ${presetId}`);
        this.setWorkingPose(applyHandPreset(this.rig, this.poseBase, this.workingPose, this.handSide, presetId));
        this.syncStudioPanel();
    }

    fixCurrentPose() {
        if (!this.rig) return;
        this.pushUndo('Fix Pose');
        this.setWorkingPose(fixPoseProblems(this.rig, this.poseBase, this.workingPose));
        this.statusKind = 'success';
        this.statusNote = tr('anim_studio_fixed', 'Fixed the pose.');
        this.updateHeader();
        this.syncStudioPanel();
    }

    // =========================================================================
    // Frame-by-frame strip
    // =========================================================================

    scheduleFilmstrip() {
        if (this.tab !== 'make' || this.view !== 'studio') return;
        clearTimeout(this._filmTimer);
        this._filmTimer = setTimeout(() => this.renderFilmstrip(), 160);
    }

    renderFilmstrip() {
        const track = this.page?.querySelector('#anim-filmstrip-track');
        if (!track || !this.viewer || !this.target?.skeleton || !this.baseTrs || this.tab !== 'make') return;
        const total = this.getTotalFrames();
        const parents = this.target.skeleton.parents;
        const count = parents.length;
        if (!count || !this.keyframes.length) return;

        const basis = this.viewer.getViewBasis();
        const signature = JSON.stringify([
            total, this.makeSmoothLoop, this.useRestPoseBase,
            basis.right.map(v => v.toFixed(3)), basis.up.map(v => v.toFixed(3)),
            this.keyframes.map(k => [k.frame, k.easing, [...k.bones.entries()].map(([b, d]) => [b, d.rx, d.ry, d.rz, d.tx, d.ty, d.tz])])
        ]);
        if (signature === this._filmSignature && track.childElementCount === total + 1) {
            this.syncFilmstripCurrent();
            return;
        }
        this._filmSignature = signature;

        if (track.childElementCount !== total + 1) {
            const cells = [];
            for (let f = 0; f <= total; f++) {
                cells.push(`<button type="button" class="anim-film-frame" data-film-frame="${f}" title="${escapeAttr(tr('anim_studio_frame_n', 'Frame {0}', f))}"><canvas width="80" height="104"></canvas><span>${f}</span></button>`);
            }
            track.innerHTML = cells.join('');
        }

        // Which bones to draw: the body, without fingers and helper nodes.
        const fingerBones = new Set();
        if (this.rig) ['l', 'r'].forEach(s => (this.rig.fingers[s] || []).forEach(fg => fg.bones.forEach(b => fingerBones.add(b))));
        const drawSet = new Set((this.rig ? this.rig.bodyBones : [...Array(count).keys()]).filter(b => b !== 0 && !fingerBones.has(b)));
        const lines = [];
        drawSet.forEach(b => { if (drawSet.has(parents[b])) lines.push([parents[b], b]); });
        const head = this.rig?.head ?? -1;

        const { right, up } = basis;
        const pos = new Float32Array(count * 3);
        const frames = [];
        let minX = Infinity, maxX = -Infinity, minY = Infinity, maxY = -Infinity;
        for (let f = 0; f <= total; f++) {
            const seg = this.segmentAtTime(f / this.makeFps);
            this.evaluateWorldPose(seg.m0, seg.m1, seg.u, pos, null);
            const pts = new Float32Array(count * 2);
            drawSet.forEach(b => {
                const x = pos[b * 3], y = pos[b * 3 + 1], z = pos[b * 3 + 2];
                const sx = x * right[0] + y * right[1] + z * right[2];
                const sy = x * up[0] + y * up[1] + z * up[2];
                pts[b * 2] = sx;
                pts[b * 2 + 1] = sy;
                if (sx < minX) minX = sx;
                if (sx > maxX) maxX = sx;
                if (sy < minY) minY = sy;
                if (sy > maxY) maxY = sy;
            });
            frames.push(pts);
        }
        const spanX = Math.max(maxX - minX, 1e-3);
        const spanY = Math.max(maxY - minY, 1e-3);
        const css = getComputedStyle(document.documentElement);
        const lineColor = css.getPropertyValue('--primary-green').trim() || '#7fd07f';

        const keyFrames = new Set(this.keyframes.map(k => Math.round(k.frame)));
        const cells = track.querySelectorAll('[data-film-frame]');
        cells.forEach((cell, f) => {
            cell.classList.toggle('is-key', keyFrames.has(f));
            cell.classList.toggle('is-current', f === this.makeFrame);
            const canvas = cell.querySelector('canvas');
            const ctx = canvas?.getContext('2d');
            if (!ctx) return;
            const W = canvas.width, H = canvas.height, pad = 8;
            const s = Math.min((W - pad * 2) / spanX, (H - pad * 2) / spanY);
            const ox = (W - spanX * s) / 2, oy = (H - spanY * s) / 2;
            const px = (b) => ox + (frames[f][b * 2] - minX) * s;
            const py = (b) => H - (oy + (frames[f][b * 2 + 1] - minY) * s);
            ctx.clearRect(0, 0, W, H);
            ctx.strokeStyle = lineColor;
            ctx.lineWidth = 2;
            ctx.lineCap = 'round';
            ctx.beginPath();
            for (const [a, b] of lines) {
                ctx.moveTo(px(a), py(a));
                ctx.lineTo(px(b), py(b));
            }
            ctx.stroke();
            if (head >= 0 && drawSet.has(head)) {
                ctx.beginPath();
                ctx.arc(px(head), py(head), Math.max(3, this.rig.height * 0.05 * s), 0, Math.PI * 2);
                ctx.stroke();
            }
        });
        this.syncFilmstripCurrent(true);
    }

    syncFilmstripCurrent(scroll = true) {
        const track = this.page?.querySelector('#anim-filmstrip-track');
        if (!track) return;
        track.querySelector('.anim-film-frame.is-current')?.classList.remove('is-current');
        const cell = track.querySelector(`[data-film-frame="${this.makeFrame}"]`);
        if (!cell) return;
        cell.classList.add('is-current');
        if (!scroll) return;
        const left = cell.offsetLeft - track.offsetLeft;
        if (left < track.scrollLeft) track.scrollLeft = left - 8;
        else if (left + cell.offsetWidth > track.scrollLeft + track.clientWidth) track.scrollLeft = left + cell.offsetWidth - track.clientWidth + 8;
    }

    selectBone(boneIdx) {
        if (!this.target || boneIdx < 0 || boneIdx >= this.target.skeleton.names.length) return;
        this.selectedBoneIndex = boneIdx;
        const match = (this.target.bodyParts || []).find(p => p.primaryBone === boneIdx || (p.bones && p.bones.includes(boneIdx)));
        this.selectedPartId = match ? match.id : '';
        this.viewer?.setSelectedBone(boneIdx);
        this.syncStudioPanel();
    }

    setBoneAxis(boneIdx, axis, val, { skipUndo = false } = {}) {
        if (!skipUndo) this.pushUndo('Pose Joint');
        if (this._pendingUndo) this._pendingUndo.dirty = true;
        this.makePlaying = false;
        this.stopMakeLoop();
        const cur = this.workingPose.get(boneIdx) || { rx: 0, ry: 0, rz: 0, tx: 0, ty: 0, tz: 0 };
        cur[axis] = val;
        this.workingPose.set(boneIdx, cur);
        const part = (this.target.bodyParts || []).find(p => p.id === this.selectedPartId);
        if (part && part.id === 'tail' && Array.isArray(part.bones) && part.bones.length > 1) {
            for (let i = 1; i < Math.min(part.bones.length, 4); i++) {
                this.workingPose.set(part.bones[i], { ...cur });
            }
        }
        if (this.naturalLimits && this.rig && limitBone(this.rig, this.workingPose, boneIdx)) {
            this.syncPoseSlidersOnly();
        }

        if (this.autoKey) {
            const existing = this.getKeyframeAtFrame(this.makeFrame);
            if (existing) {
                existing.bones = cloneBoneMap(this.workingPose);
            } else {
                this.keyframes.push({
                    id: Date.now() + Math.random(),
                    frame: this.makeFrame,
                    time: this.makeFrame / this.makeFps,
                    easing: 'smooth',
                    bones: cloneBoneMap(this.workingPose)
                });
                this.sortKeyframes();
            }
            this.workingDirty = false;
        } else {
            this.workingDirty = true;
            const saveBtn = this.page?.querySelector('#anim-kf-save');
            if (saveBtn) saveBtn.classList.add('anim-btn-save-dirty');
        }

        this.renderCurrentMakePose();
        this.updateOnionSkin();
        this.updateStageBadge();
        const partBtn = this.page?.querySelector(`[data-part-id="${this.selectedPartId}"]`);
        partBtn?.classList.toggle('modified', this.hasDeltaOnMap(this.workingPose, boneIdx));
    }

    get poseBase() {
        return this.useRestPoseBase ? this.refTrs : this.baseTrs;
    }

    evaluateWorldPose(m0, m1, u, outPos, outMat) {
        computeWorld(this.poseBase, this.target.skeleton.parents, m0, m1, u, outPos, outMat);
    }

    renderCurrentMakePose() {
        if (!this.viewer || !this.target?.skeleton || !this.baseTrs) return;
        const count = this.target.skeleton.parents.length;
        if (!count) return;
        if (!this._fkWorldPos || this._fkWorldPos.length !== count * 3) {
            this._fkWorldPos = new Float32Array(count * 3);
            this._fkWorldMat = new Float32Array(count * 12);
        }
        if (this.workingDirty || this.getKeyframeAtFrame(this.makeFrame)) {
            this.evaluateWorldPose(this.workingPose, this.workingPose, 0, this._fkWorldPos, this._fkWorldMat);
            this.viewer.setLivePose(this._fkWorldPos, this._fkWorldMat);
        } else {
            this.renderMakeFrameAt(this.makeFrame / this.makeFps);
        }
        this.updatePoseCheck();
        this.scheduleFilmstrip();
    }

    updateOnionSkin() {
        if (!this.viewer || !this.target?.skeleton || !this.baseTrs) return;
        if (this.tab !== 'make' || !this.onionSkin || this.makePlaying || this.keyframes.length < 2) {
            this.viewer.setGhostPoses(null, null);
            return;
        }
        const count = this.target.skeleton.parents.length;
        if (!count) return;
        this.sortKeyframes();
        const prevKf = [...this.keyframes].reverse().find(k => k.frame < this.makeFrame) || null;
        const nextKf = this.keyframes.find(k => k.frame > this.makeFrame) || null;
        let prevPos = null;
        let nextPos = null;
        if (prevKf) {
            prevPos = new Float32Array(count * 3);
            this.evaluateWorldPose(prevKf.bones, prevKf.bones, 0, prevPos, null);
        }
        if (nextKf) {
            nextPos = new Float32Array(count * 3);
            this.evaluateWorldPose(nextKf.bones, nextKf.bones, 0, nextPos, null);
        }
        this.viewer.setGhostPoses(prevPos, nextPos);
    }

    startMakeLoop() {
        this.stopMakeLoop();
        this.viewer?.setGhostPoses(null, null);
        this.viewer?.setBoneMarkers([], []);
        this.makeLastTs = 0;
        const tick = (ts) => {
            if (!this.makePlaying || this.tab !== 'make' || this.view !== 'studio' || !this.page) {
                this.makeRaf = 0;
                return;
            }
            if (!this.makeLastTs) this.makeLastTs = ts;
            const dt = Math.min(0.1, (ts - this.makeLastTs) / 1000) * this.makePlaybackSpeed;
            this.makeLastTs = ts;
            this.makeTime += dt;
            if (this.makeTime >= this.makeDuration) {
                if (this.makeLooping) this.makeTime %= this.makeDuration;
                else { this.makeTime = this.makeDuration; this.makePlaying = false; }
            }
            this.makeFrame = Math.min(this.getTotalFrames(), Math.round(this.makeTime * this.makeFps));
            this.renderMakeFrameAt(this.makeTime);
            this.syncTransportUi();
            this.syncPlayheadOnly();
            this.updateStageBadge();
            if (this.makePlaying) this.makeRaf = requestAnimationFrame(tick);
            else {
                this.makeRaf = 0;
                this.goToFrame(this.makeFrame);
            }
        };
        this.makeRaf = requestAnimationFrame(tick);
    }

    syncPlayheadOnly() {
        const total = this.getTotalFrames();
        const pct = total > 0 ? (this.makeFrame / total) * 100 : 0;
        const ph = this.page?.querySelector('#anim-playhead');
        if (ph) ph.style.left = `${pct.toFixed(2)}%`;
        const fIn = this.page?.querySelector('#anim-frame-input');
        if (fIn && document.activeElement !== fIn) fIn.value = String(this.makeFrame);
        this.syncFilmstripCurrent();
    }

    stopMakeLoop() {
        if (this.makeRaf) {
            cancelAnimationFrame(this.makeRaf);
            this.makeRaf = 0;
        }
    }

    renderMakeFrameAt(time) {
        if (!this.viewer || !this.target?.skeleton || !this.baseTrs) return;
        const count = this.target.skeleton.parents.length;
        const seg = this.segmentAtTime(time);
        if (!count || !seg) return;
        if (!this._fkWorldPos || this._fkWorldPos.length !== count * 3) {
            this._fkWorldPos = new Float32Array(count * 3);
            this._fkWorldMat = new Float32Array(count * 12);
        }
        this.evaluateWorldPose(seg.m0, seg.m1, seg.u, this._fkWorldPos, this._fkWorldMat);
        this.viewer.setLivePose(this._fkWorldPos, this._fkWorldMat);
    }

    // =========================================================================
    // Playback Transport Sync
    // =========================================================================

    togglePlayback() {
        if (this.tab === 'make') {
            this.makePlaying = !this.makePlaying;
            if (this.makePlaying) {
                if (!this.makeLooping && this.makeTime >= this.makeDuration) this.makeTime = 0;
                this.startMakeLoop();
            } else {
                this.stopMakeLoop();
                this.goToFrame(Math.round(this.makeTime * this.makeFps));
                return;
            }
            this.updateStageBadge();
            this.syncTransportUi();
        } else if (this.viewer) {
            this.viewer.toggle();
            if (this.viewer.isPlaying()) this.startPreviewLoop();
            this.syncTransportUi();
        }
    }

    startPreviewLoop() {
        this.stopPreviewLoop();
        const tick = () => {
            if (!this.viewer || this.tab !== 'replace' || this.view !== 'studio' || !this.page) {
                this.previewRaf = 0;
                return;
            }
            this.syncTransportUi();
            if (this.viewer.isPlaying()) this.previewRaf = requestAnimationFrame(tick);
            else this.previewRaf = 0;
        };
        this.previewRaf = requestAnimationFrame(tick);
    }

    stopPreviewLoop() {
        if (this.previewRaf) {
            cancelAnimationFrame(this.previewRaf);
            this.previewRaf = 0;
        }
    }

    syncTransportUi() {
        const playIcon = this.page?.querySelector('#anim-icon-play');
        const pauseIcon = this.page?.querySelector('#anim-icon-pause');
        const seek = this.page?.querySelector('#anim-seek-slider');
        const label = this.page?.querySelector('#anim-time-label');
        if (!playIcon || !pauseIcon || !seek || !label) return;

        const isMake = this.tab === 'make';
        const playing = isMake ? this.makePlaying : Boolean(this.viewer?.isPlaying());
        const dur = isMake ? this.makeDuration : (this.viewer?.getDuration() || 0);
        const rawCur = isMake ? this.makeTime : (this.viewer?.getTime() || 0);
        const cur = dur > 0 ? Math.max(0, Math.min(dur, rawCur)) : 0;
        const frac = dur > 0 ? Math.max(0, Math.min(1, cur / dur)) : 0;

        playIcon.hidden = playing;
        pauseIcon.hidden = !playing;
        seek.value = String(Math.round(frac * 1000));
        seek.style.setProperty('--value', `${(frac * 100).toFixed(2)}%`);
        label.textContent = isMake
            ? `F${this.makeFrame}/${this.getTotalFrames()} · ${fmtSec(cur)}`
            : `${fmtSec(cur)} / ${fmtSec(dur)}`;
    }

    // =========================================================================
    // Apply / Export
    // =========================================================================

    canApply() {
        if (this.applying || !this.target || !this.target.isTagfile) return false;
        if (this.tab === 'make') return this.keyframes.length >= 1;
        if (this.replaceKind === 'tweak') return true;
        return Boolean(this.sourceInfo && this.sourceInfo.sourceKind === this.replaceKind);
    }

    serializeKeyframes() {
        this.sortKeyframes();
        return this.keyframes.map(kf => {
            const bones = [];
            kf.bones.forEach((d, idx) => {
                if (this.hasDeltaOnBone(kf, idx)) {
                    bones.push({
                        boneIndex: idx,
                        boneName: this.target?.skeleton?.names?.[idx] || '',
                        rx: d.rx || 0, ry: d.ry || 0, rz: d.rz || 0,
                        tx: d.tx || 0, ty: d.ty || 0, tz: d.tz || 0
                    });
                }
            });
            return { frame: kf.frame, time: kf.time, easing: kf.easing || 'smooth', bones };
        });
    }

    exportProjectObject() {
        return {
            format: 'f76-animation-studio-v1',
            targetPath: this.target?.entryPath || '',
            actorId: this.target?.actorId || '',
            fps: this.makeFps,
            duration: this.makeDuration,
            smoothLoop: this.makeSmoothLoop,
            useRestPoseBase: this.useRestPoseBase,
            keyframes: this.serializeKeyframes()
        };
    }

    loadProjectFromJson(jsonText) {
        try {
            const data = JSON.parse(jsonText);
            const names = this.target?.skeleton?.names || [];
            const nameMap = new Map(names.map((n, i) => [n.toLowerCase(), i]));
            this.pushUndo('Load Project');
            this.makeDuration = Math.max(0.5, Math.min(15, Number(data.duration) || 2));
            this.makeSmoothLoop = data.smoothLoop !== false;
            if (typeof data.useRestPoseBase === 'boolean') this.useRestPoseBase = data.useRestPoseBase;
            const loaded = [];
            for (const kf of (data.keyframes || [])) {
                const map = new Map();
                for (const b of (kf.bones || [])) {
                    let idx = -1;
                    if (b.boneName && nameMap.has(String(b.boneName).toLowerCase())) {
                        idx = nameMap.get(String(b.boneName).toLowerCase());
                    } else if (Number.isInteger(b.boneIndex) && b.boneIndex >= 0 && b.boneIndex < names.length) {
                        idx = b.boneIndex;
                    }
                    if (idx >= 0) {
                        map.set(idx, {
                            rx: Number(b.rx) || 0, ry: Number(b.ry) || 0, rz: Number(b.rz) || 0,
                            tx: Number(b.tx) || 0, ty: Number(b.ty) || 0, tz: Number(b.tz) || 0
                        });
                    }
                }
                const tVal = Number(kf.time) || 0;
                const frameVal = Number.isFinite(Number(kf.frame))
                    ? Math.round(Number(kf.frame))
                    : Math.round(tVal * this.makeFps);
                loaded.push({
                    id: Math.random(),
                    frame: frameVal,
                    time: frameVal / this.makeFps,
                    easing: typeof kf.easing === 'string' ? kf.easing : 'smooth',
                    bones: map
                });
            }
            if (loaded.length >= 1) {
                this.keyframes = loaded;
                this.sortKeyframes();
                this.goToFrame(this.keyframes[0].frame);
                this.statusKind = 'success';
                this.statusNote = tr('anim_studio_proj_loaded', 'Loaded project.');
                this.updateHeader();
            }
        } catch (err) {
            this.statusKind = 'error';
            this.statusNote = `Could not read project: ${err.message}`;
            this.updateHeader();
        }
    }

    apply(outputMode) {
        if (!this.canApply()) return;
        this.applying = true;
        this.statusNote = tr('anim_studio_building', 'Encoding Fallout 76 animation...');
        this.statusKind = 'info';
        this.applyRequestId = ++this.requestId;
        this.updateHeader();

        const mode = this.tab === 'make'
            ? 'make'
            : (this.replaceKind === 'tweak' ? 'tweak' : 'replace');

        this.post({
            type: 'ANIM_STUDIO_APPLY',
            requestId: this.applyRequestId,
            mode,
            outputMode,
            modName: this.modName,
            useLoadedSource: mode === 'replace',
            useRestPoseBase: this.useRestPoseBase,
            duration: this.makeDuration,
            smoothLoop: this.tab === 'make' ? this.makeSmoothLoop : this.tweak.smoothLoop,
            speed: this.tweak.speed,
            reverse: this.tweak.reverse,
            freeze: this.tweak.freeze,
            freezeFraction: this.tweak.freezeFraction,
            keyframes: mode === 'make' ? this.serializeKeyframes() : []
        });
    }

    // =========================================================================
    // Host IPC Message Handler
    // =========================================================================

    handleMessage(data) {
        if (!this.page) return;

        if (data.type === 'ANIM_STUDIO_DROPPED_FILE' && data.filePath) {
            const path = String(data.filePath);
            if (this.view === 'picker' && path.toLowerCase().endsWith('.hkx')) {
                this.view = 'studio';
                this.targetLoading = true;
                this.targetError = '';
                this.targetRequestId = ++this.requestId;
                this.renderBody();
                this.post({ type: 'ANIM_STUDIO_LOAD_TARGET', requestId: this.targetRequestId, archive: '', entryPath: path, sourceFile: path, isFolder: false });
            } else if (this.view === 'studio' && this.target) {
                this.tab = 'replace';
                this.replaceKind = 'file';
                this.sourceLoading = true;
                this.sourceError = '';
                this.sourceRequestId = ++this.requestId;
                this.syncStudioPanel();
                this.post({ type: 'ANIM_STUDIO_LOAD_FILE_SOURCE', requestId: this.sourceRequestId, filePath: path });
            }
            return;
        }

        if (data.type === 'ANIM_STUDIO_CATALOG_RESULT') {
            if (data.requestId === this.pickerRequestId) {
                this.pickerLoading = false;
                if (data.ok) {
                    this.hasGameData = Boolean(data.hasGameData);
                    if (Array.isArray(data.actors)) this.actors = data.actors;
                    this.pickerEntries = Array.isArray(data.entries) ? data.entries : [];
                    this.pickerTotal = Number(data.total) || 0;
                }
                if (this.view === 'picker') {
                    const actorsEl = this.page.querySelector('#anim-picker-actors-list');
                    if (actorsEl && Array.isArray(data.actors)) {
                        const actorItems = [
                            { id: 'all', label: tr('anim_studio_all_actors', 'All Characters & Creatures'), count: this.actors.reduce((a, b) => a + b.count, 0) },
                            ...this.actors
                        ];
                        actorsEl.innerHTML = actorItems.map(a => `
                            <button type="button" class="anim-actor-btn${this.pickerActor === a.id ? ' active' : ''}" data-actor="${escapeAttr(a.id)}">
                                <span class="anim-actor-name">${escapeHtml(a.label)}</span>
                                <span class="anim-actor-count">${a.count.toLocaleString()}</span>
                            </button>
                        `).join('');
                    }
                    const entriesEl = this.page.querySelector('#anim-picker-entries');
                    if (entriesEl) {
                        entriesEl.innerHTML = this.renderPickerEntriesHtml();
                        if (window.lucide) window.lucide.createIcons();
                    }
                }
            } else if (data.requestId === this.swapRequestId) {
                this.swapLoading = false;
                this.swapEntries = data.ok && Array.isArray(data.entries) ? data.entries : [];
                this.swapTotal = Number(data.total) || 0;
                if (this.view === 'studio' && this.tab === 'replace' && this.replaceKind === 'game') {
                    const list = this.page.querySelector('#anim-swap-list');
                    if (list) {
                        list.innerHTML = this.swapEntries.length === 0
                            ? `<div class="anim-empty-state">${escapeHtml(tr('anim_studio_no_matches', 'No animations found.'))}</div>`
                            : this.swapEntries.map((e, i) => `
                                <button type="button" class="anim-swap-row${this.swapSelectedPath === e.path ? ' active' : ''}" data-swap-idx="${i}">
                                    <span class="anim-swap-name">${escapeHtml(e.friendlyName)}</span>
                                    <span class="anim-swap-meta">${escapeHtml(this.swapAllActors ? e.actorLabel : e.category)}</span>
                                </button>
                            `).join('');
                    }
                }
            }
            return;
        }

        if (data.type === 'ANIM_STUDIO_TARGET_LOADED' && data.requestId === this.targetRequestId) {
            this.targetLoading = false;
            if (!data.ok) {
                this.targetError = data.error || 'Could not load animation.';
                this.renderBody();
                return;
            }
            this.target = data;
            this.baseTrs = b64ToF32(data.skeleton.baseTrs);
            this.refTrs = b64ToF32(data.skeleton.refTrs);
            try {
                this.rig = buildRig(data, this.baseTrs, this.refTrs);
            } catch (err) {
                console.warn('[AnimStudio] Posing helpers unavailable for this skeleton:', err);
                this.rig = null;
            }
            this.modName = `${data.actorLabel.replace(/[^a-zA-Z0-9]+/g, '')}_${data.friendlyName.replace(/[^a-zA-Z0-9]+/g, '')}_Custom`;
            const parts = data.bodyParts || [];
            if (parts.length > 0) {
                this.selectedPartId = parts[0].id;
                this.selectedBoneIndex = parts[0].primaryBone;
            } else {
                this.selectedPartId = '';
                this.selectedBoneIndex = 0;
            }
            this.swapEntries = [];
            this.swapSelectedPath = '';
            this.renderBody();
            return;
        }

        if (data.type === 'ANIM_STUDIO_SOURCE_LOADED' && data.requestId === this.sourceRequestId) {
            this.sourceLoading = false;
            if (!data.ok) {
                this.sourceError = data.error || 'Could not import animation file.';
                this.sourceInfo = null;
            } else {
                this.sourceError = '';
                this.sourceInfo = data;
                if (data.animation && this.viewer) {
                    this.viewer.setAnimationData(data.animation);
                    this.viewer.play();
                    this.startPreviewLoop();
                }
            }
            this.syncStudioPanel();
            this.renderToolbarActions();
            return;
        }

        if (data.type === 'ANIM_STUDIO_MODEL_RELOADED' && data.requestId === this.modelReloadRequestId) {
            if (data.ok && data.mesh && this.target) {
                this.target.mesh = data.mesh;
                this.mountViewport();
            }
            return;
        }

        if (data.type === 'ANIM_STUDIO_TWEAK_PREVIEW' && data.requestId === this.tweakRequestId) {
            if (data.ok && data.animation && this.viewer) {
                this.viewer.setAnimationData(data.animation);
                this.viewer.play();
                this.startPreviewLoop();
                this.updateStageBadge();
            }
            return;
        }

        if (data.type === 'ANIM_STUDIO_PROJECT_LOADED' && data.requestId === this.projectLoadRequestId) {
            if (data.ok && data.projectJson) this.loadProjectFromJson(data.projectJson);
            return;
        }

        if (data.type === 'ANIM_STUDIO_PROJECT_SAVED') {
            this.statusKind = data.ok ? 'success' : 'error';
            this.statusNote = data.ok
                ? tr('anim_studio_proj_saved', 'Saved {0}', data.name || '')
                : (data.error || 'Could not save project.');
            this.updateHeader();
            return;
        }

        if (data.type === 'ANIM_STUDIO_APPLY_RESULT' && data.requestId === this.applyRequestId) {
            this.applying = false;
            if (data.cancelled) {
                this.statusNote = '';
                this.updateHeader();
                return;
            }
            if (!data.ok) {
                this.statusKind = 'error';
                this.statusNote = data.error || 'Failed to encode animation.';
                this.updateHeader();
                return;
            }

            if (data.outputMode === 'stage') {
                const archiveKey = this.workspaceArchiveKey;
                const file = { path: data.entryPath, source: data.source, size: data.size };
                this.close();
                this.manager.applySoundReplacements(archiveKey, [file]);
                this.manager.showStatus('success', tr('anim_studio_staged_ok', 'Animation replaced! Click Save / Create Bundle to pack your BA2.'));
            } else if (data.outputMode === 'install_ba2') {
                this.statusKind = 'success';
                this.statusNote = tr('anim_studio_installed_ok', 'Created {0} and added it to your mods!', data.ba2Name || '');
                this.updateHeader();
                if (this.manager?.showStatus) {
                    this.manager.showStatus('success', tr('anim_studio_installed_ok', 'Created {0} and added it to your mods!', data.ba2Name || ''));
                }
            } else if (data.outputMode === 'export_hkx') {
                this.statusKind = 'success';
                this.statusNote = tr('anim_studio_exported_hkx', 'Saved HKX animation file!');
                this.updateHeader();
            }
        }
    }
}
