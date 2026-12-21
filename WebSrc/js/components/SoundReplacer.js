import { escapeAttr, escapeHtml } from '../utils/htmlSafe.js';

const OVERLAY_ID = 'sound-replacer-overlay';
const MAX_BROWSER_DECODE_SECONDS = 10 * 60;
/** Volume range in percent. The host uses the same limits. */
const MIN_VOLUME = 10;
const MAX_VOLUME = 300;

const TEXT = {
    silent: { button: 'sound_replacer_silence_count', done: 'sound_replacer_silenced' },
    file: { button: 'sound_replacer_replace_count', done: 'sound_replacer_replaced' },
    volume: { button: 'sound_replacer_volume_count', done: 'sound_replacer_volume_done' }
};

/** Sound types the host can convert to. */
const REPLACEABLE_EXTENSIONS = new Set(['xwm', 'fuz', 'wav']);

export function isReplaceableSound(path) {
    return REPLACEABLE_EXTENSIONS.has(String(path || '').split('.').pop().toLowerCase());
}

function formatLength(seconds) {
    const total = Number(seconds) || 0;
    if (total < 10) return `${total.toFixed(1)}s`;
    return `${Math.floor(total / 60)}:${String(Math.floor(total % 60)).padStart(2, '0')}`;
}

function toBase64(bytes) {
    let binary = '';
    for (let i = 0; i < bytes.length; i += 0x8000) {
        binary += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
    }
    return btoa(binary);
}

/** Decodes a sound Windows cannot read (mainly OGG) with the browser and returns it as a WAV file. */
async function decodeToWavBase64(url) {
    const response = await fetch(url);
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    const context = new OfflineAudioContext(1, 1, 48000);
    const audio = await context.decodeAudioData(await response.arrayBuffer());
    if (audio.duration > MAX_BROWSER_DECODE_SECONDS) throw new Error('too long');

    const channels = Math.min(2, audio.numberOfChannels);
    const dataBytes = audio.length * channels * 2;
    const view = new DataView(new ArrayBuffer(44 + dataBytes));
    const text = (at, value) => [...value].forEach((c, i) => view.setUint8(at + i, c.charCodeAt(0)));
    text(0, 'RIFF');
    view.setUint32(4, 36 + dataBytes, true);
    text(8, 'WAVEfmt ');
    view.setUint32(16, 16, true);
    view.setUint16(20, 1, true);
    view.setUint16(22, channels, true);
    view.setUint32(24, audio.sampleRate, true);
    view.setUint32(28, audio.sampleRate * channels * 2, true);
    view.setUint16(32, channels * 2, true);
    view.setUint16(34, 16, true);
    text(36, 'data');
    view.setUint32(40, dataBytes, true);
    for (let ch = 0; ch < channels; ch++) {
        const samples = audio.getChannelData(ch);
        for (let i = 0; i < samples.length; i++) {
            view.setInt16(44 + (i * channels + ch) * 2, Math.max(-1, Math.min(1, samples[i])) * 32767, true);
        }
    }
    return toBase64(new Uint8Array(view.buffer));
}

/**
 * The BA2 Studio sound replacer. Converts a sound, or silence, for the chosen BA2 entries, or
 * changes their volume, and hands the results to the bundle manager as normal replacements.
 */
export class SoundReplacer {
    constructor(manager) {
        this.manager = manager;
        this.requestId = 0;
        this.running = false;
        this.prefs = { sampleRate: 44100, channels: 1, matchLength: false, volume: 100 };
        this.source = null;
        /** Volume-changed file -> the file it was made from, or '' for the sound in the BA2 or folder. */
        this.volumeBases = new Map();
    }

    get overlay() {
        return document.getElementById(OVERLAY_ID);
    }

    get scope() {
        return this.scopes.find(scope => scope.id === this.scopeId);
    }

    el(name) {
        return this.overlay?.querySelector(`[data-sound="${name}"]`);
    }

    post(message) {
        window.chrome?.webview?.postMessage(message);
    }

    rememberArchive() {
        this.archiveKey = this.manager.getArchiveSelectionKey();
        this.archiveRef = this.manager.getInspectedSourceRef();
        this.archiveIsFolder = Boolean(this.manager.inspectedFolderPath);
    }

    /**
     * @param {{ scopes: { id: string, label: string, paths: string[] }[], mode?: 'silent'|'file'|'volume' }} options
     * The first scope is the one selected when the dialog opens.
     */
    open({ scopes, mode = 'silent' }) {
        const usable = (scopes || []).filter(scope => scope.paths.length > 0);
        if (this.running || usable.length === 0) return;
        this.close();
        this.rememberArchive();
        this.scopes = usable;
        this.scopeId = usable[0].id;
        this.mode = mode;
        this.loadingSource = false;
        this.sourceError = '';

        const overlay = document.createElement('div');
        overlay.id = OVERLAY_ID;
        overlay.className = 'modal-overlay active rename-mod-overlay';
        overlay.innerHTML = this.render();
        document.body.appendChild(overlay);
        if (window.lucide) window.lucide.createIcons();

        const on = (name, type, handler) => this.el(name).addEventListener(type, handler);
        on('close', 'click', () => this.close());
        on('cancel', 'click', () => this.close());
        on('browse', 'click', () => this.browse());
        on('apply', 'click', () => this.start());
        on('restore', 'click', () => this.restore());
        on('scope', 'change', (e) => { this.scopeId = e.target.value; this.sync(); });
        on('rate', 'change', (e) => { this.prefs.sampleRate = Number(e.target.value); });
        on('channels', 'change', (e) => { this.prefs.channels = Number(e.target.value); });
        on('volume', 'input', (e) => { this.prefs.volume = Number(e.target.value); this.sync(); });
        on('match', 'change', (e) => { this.prefs.matchLength = e.target.checked; });
        overlay.querySelectorAll('[data-sound-mode]').forEach(btn => btn.addEventListener('click', () => {
            this.mode = btn.dataset.soundMode;
            this.sync();
            if (this.mode === 'file' && !this.source) this.browse();
        }));
        overlay.addEventListener('mousedown', (e) => {
            if (e.target === overlay && !this.running) this.close();
        });
        this._onKey = (e) => {
            if (e.key !== 'Escape') return;
            e.stopPropagation();
            this.close();
        };
        document.addEventListener('keydown', this._onKey, true);

        this.sync();
        overlay.querySelector('.sound-replacer-modal').focus();
    }

    render() {
        const t = (key, ...args) => escapeHtml(window._t(key, ...args));
        const option = (value, label, current) =>
            `<option value="${escapeAttr(value)}" ${String(value) === String(current) ? 'selected' : ''}>${escapeHtml(label)}</option>`;
        return `
            <div class="custom-modal polished sound-replacer-modal" role="dialog" aria-modal="true" aria-labelledby="sound-replacer-title" tabindex="-1">
                <div class="rename-mod-header badge-color-header">
                    <h3 class="badge-color-title" id="sound-replacer-title">${t('sound_replacer_title')}</h3>
                    <button type="button" class="close-status" data-sound="close" aria-label="${t('cancel')}">&times;</button>
                </div>
                <div class="modal-body rename-mod-body sound-replacer-body">
                    <div class="sound-replacer-field">
                        <span class="sound-replacer-label">${t('sound_replacer_replace_with')}</span>
                        <div class="sound-replacer-choices" role="radiogroup" aria-label="${t('sound_replacer_replace_with')}">
                            <button type="button" class="sound-replacer-choice" role="radio" data-sound-mode="silent">
                                <i data-lucide="volume-off"></i><span>${t('sound_replacer_silence')}</span>
                            </button>
                            <button type="button" class="sound-replacer-choice" role="radio" data-sound-mode="file">
                                <i data-lucide="file-audio"></i><span>${t('sound_replacer_sound_file')}</span>
                            </button>
                            <button type="button" class="sound-replacer-choice" role="radio" data-sound-mode="volume">
                                <i data-lucide="volume-2"></i><span>${t('sound_replacer_volume_only')}</span>
                            </button>
                        </div>
                    </div>
                    <div class="sound-replacer-source" data-sound-for="file">
                        <div class="sound-replacer-source-text">
                            <div class="sound-replacer-source-name" data-sound="source-name"></div>
                            <div class="sound-replacer-source-meta" data-sound="source-meta"></div>
                        </div>
                        <button type="button" class="btn-popup secondary" data-sound="browse">
                            <i data-lucide="folder-open"></i><span>${t('sound_replacer_browse')}</span>
                        </button>
                    </div>
                    <label class="sound-replacer-field" data-sound-for="file volume">
                        <span class="sound-replacer-label">${t('preview_audio_volume')}</span>
                        <span class="sound-replacer-volume">
                            <input type="range" class="tweak-range" data-sound="volume"
                                min="${MIN_VOLUME}" max="${MAX_VOLUME}" step="5" value="${this.prefs.volume}">
                            <output class="sound-replacer-volume-value" data-sound="volume-value"></output>
                        </span>
                    </label>
                    <p class="sound-replacer-hint" data-sound-for="volume">${t('sound_replacer_volume_hint')}</p>
                    <label class="sound-replacer-field">
                        <span class="sound-replacer-label">${t('sound_replacer_apply_to')}</span>
                        <select class="tweak-select" data-sound="scope">
                            ${this.scopes.map(scope => option(scope.id, scope.label, this.scopeId)).join('')}
                        </select>
                    </label>
                    <div class="sound-replacer-row" data-sound-for="silent file">
                        <label class="sound-replacer-field">
                            <span class="sound-replacer-label">${t('sound_replacer_sample_rate')}</span>
                            <select class="tweak-select" data-sound="rate">
                                ${[44100, 48000, 22050].map(rate => option(rate, `${rate} Hz`, this.prefs.sampleRate)).join('')}
                            </select>
                        </label>
                        <label class="sound-replacer-field">
                            <span class="sound-replacer-label">${t('sound_replacer_channels')}</span>
                            <select class="tweak-select" data-sound="channels">
                                ${option(1, window._t('preview_audio_mono'), this.prefs.channels)}
                                ${option(2, window._t('preview_audio_stereo'), this.prefs.channels)}
                            </select>
                        </label>
                    </div>
                    <p class="sound-replacer-hint" data-sound-for="silent file">${t('sound_replacer_format_hint')}</p>
                    <div class="sound-replacer-toggle" data-sound-for="silent file">
                        <div>
                            <div class="sound-replacer-toggle-title">${t('sound_replacer_match_length')}</div>
                            <div class="sound-replacer-hint" data-sound="match-hint"></div>
                        </div>
                        <label class="switch">
                            <input type="checkbox" data-sound="match" aria-label="${t('sound_replacer_match_length')}">
                            <span class="slider"></span>
                        </label>
                    </div>
                    <div class="sound-replacer-progress" data-sound="progress" hidden>
                        <div class="sound-replacer-progress-track"><div class="sound-replacer-progress-fill" data-sound="progress-fill"></div></div>
                        <div class="sound-replacer-hint" data-sound="progress-text" aria-live="polite"></div>
                    </div>
                </div>
                <div class="modal-footer rename-mod-footer">
                    <button type="button" class="btn-popup secondary sound-replacer-restore" data-sound="restore"></button>
                    <button type="button" class="btn-popup secondary" data-sound="cancel">${t('cancel')}</button>
                    <button type="button" class="btn-popup primary" data-sound="apply"></button>
                </div>
            </div>
        `;
    }

    /** Paths in the current scope that have a replacement the user could undo. */
    replacedPaths() {
        return this.scope.paths.filter(path => this.manager.isReplacedFile(this.archiveKey, path));
    }

    /** Paths in the current scope whose volume was already changed. */
    adjustedPaths() {
        return this.scope.paths.filter(path => this.volumeBases.has(this.manager.getReplacement(this.archiveKey, path)));
    }

    describeSource() {
        const t = window._t;
        if (this.sourceError) return this.sourceError;
        if (this.loadingSource) return t('preview_loading');
        if (!this.source) return t('sound_replacer_formats');
        return [
            formatLength(this.source.duration),
            `${this.source.sampleRate} Hz`,
            this.source.channels === 1 ? t('preview_audio_mono')
                : this.source.channels === 2 ? t('preview_audio_stereo')
                    : t('preview_audio_channels', this.source.channels)
        ].join(' • ');
    }

    sync() {
        if (!this.overlay) return;
        const t = window._t;
        this.overlay.querySelectorAll('[data-sound-mode]').forEach(btn => {
            const active = btn.dataset.soundMode === this.mode;
            btn.classList.toggle('sound-replacer-choice--active', active);
            btn.setAttribute('aria-checked', String(active));
        });

        this.overlay.querySelectorAll('[data-sound-for]').forEach(part => {
            part.hidden = !part.dataset.soundFor.split(' ').includes(this.mode);
        });
        this.showVolume();
        const name = this.el('source-name');
        name.textContent = this.source?.name || t('sound_replacer_no_file');
        name.title = this.source?.name || '';
        const meta = this.el('source-meta');
        meta.classList.toggle('sound-replacer-error', Boolean(this.sourceError));
        meta.textContent = this.describeSource();

        const silent = this.mode === 'silent';
        const match = this.el('match');
        match.checked = silent || this.prefs.matchLength;
        this.el('match-hint').textContent = t(silent ? 'sound_replacer_match_silent' : 'sound_replacer_match_hint');

        const apply = this.el('apply');
        apply.textContent = t(TEXT[this.mode].button,
            this.scope.paths.length.toLocaleString());
        const replaced = this.replacedPaths().length;
        const restore = this.el('restore');
        restore.hidden = replaced === 0;
        restore.textContent = t('sound_replacer_restore', replaced.toLocaleString());

        this.overlay.querySelectorAll('select, [data-sound="volume"], [data-sound-mode], [data-sound="restore"]')
            .forEach(control => { control.disabled = this.running; });
        match.disabled = this.running || silent;
        this.el('browse').disabled = this.running || this.loadingSource;
        apply.disabled = this.running || !this.canStart();
        this.el('progress').hidden = !this.running;
    }

    showVolume() {
        const percent = this.prefs.volume;
        const position = (percent - MIN_VOLUME) / (MAX_VOLUME - MIN_VOLUME) * 100;
        this.el('volume').style.setProperty('--value', `${position}%`);
        this.el('volume').setAttribute('aria-valuetext', `${percent}%`);
        this.el('volume-value').textContent = `${percent}%`;
    }

    browse() {
        if (this.running) return;
        this.sourceRequestId = ++this.requestId;
        this.post({ type: 'BUNDLE_SOUND_PICK_SOURCE', requestId: this.sourceRequestId });
    }

    canStart() {
        if (this.mode === 'file') return Boolean(this.source) && !this.loadingSource;
        if (this.mode === 'volume') return this.prefs.volume !== 100 || this.adjustedPaths().length > 0;
        return true;
    }

    start() {
        if (this.running || !this.canStart()) return;
        if (this.mode === 'volume' && this.prefs.volume === 100) this.resetVolume();
        else this.run(this.scope.paths);
    }

    /** Silences sounds straight away, without showing the dialog. */
    silenceNow(paths) {
        if (this.running || paths.length === 0) return;
        this.rememberArchive();
        this.mode = 'silent';
        this.run(paths);
    }

    /** Puts sounds back to how they were before their volume was changed. */
    resetVolume() {
        const files = this.adjustedPaths().map(path => ({
            path,
            source: this.volumeBases.get(this.manager.getReplacement(this.archiveKey, path))
        }));
        this.close();
        this.manager.undoReplacements(this.archiveKey, files.filter(file => !file.source).map(file => file.path));
        const replaced = files.filter(file => file.source);
        if (replaced.length > 0) this.manager.applySoundReplacements(this.archiveKey, replaced);
        this.manager.showStatus('success', window._t(TEXT.volume.done, files.length.toLocaleString()));
    }

    /** The file a sound is read from, or '' to read it from the BA2 or folder. */
    sourceFor(path) {
        const current = this.manager.getReplacement(this.archiveKey, path);
        if (this.mode !== 'volume') return this.manager.isOverlayAddition(this.archiveKey, path) ? current : '';
        // Start from the untouched sound each time, so changes do not add up and quality is not lost twice.
        return this.volumeBases.get(current) ?? current;
    }

    run(paths) {
        this.running = true;
        this.runMode = this.mode;
        this.runSources = new Map(paths.map(path => [path, this.sourceFor(path)]));
        this.runRequestId = ++this.requestId;
        this.sync();
        this.showProgress(0, paths.length);
        this.post({
            type: 'BUNDLE_SOUND_REPLACE',
            requestId: this.runRequestId,
            archive: this.archiveRef,
            isFolder: this.archiveIsFolder,
            sourcePath: this.mode === 'file' ? this.source.path : '',
            volumeOnly: this.mode === 'volume',
            sampleRate: this.prefs.sampleRate,
            channels: this.prefs.channels,
            matchLength: this.prefs.matchLength,
            volume: this.prefs.volume / 100,
            files: paths.map(path => ({ path, source: this.runSources.get(path) }))
        });
    }

    restore() {
        const paths = this.replacedPaths();
        this.close();
        this.manager.undoReplacements(this.archiveKey, paths);
    }

    showProgress(done, total) {
        if (!this.overlay) return;
        this.el('progress-fill').style.width = `${total ? (done / total) * 100 : 0}%`;
        this.el('progress-text').textContent = window._t('sound_replacer_progress', done.toLocaleString(), total.toLocaleString());
    }

    close() {
        if (this.running) {
            this.post({ type: 'BUNDLE_SOUND_CANCEL' });
            this.running = false;
            this.runRequestId = 0;
        }
        this.sourceRequestId = 0;
        if (this._onKey) document.removeEventListener('keydown', this._onKey, true);
        this._onKey = null;
        this.overlay?.remove();
    }

    handleMessage(data) {
        const forSource = data.requestId === this.sourceRequestId;
        const forRun = data.requestId === this.runRequestId;
        if (data.type === 'BUNDLE_SOUND_READING' && forSource) {
            this.loadingSource = true;
            this.sourceError = '';
            this.source = null;
            this.sync();
        } else if (data.type === 'BUNDLE_SOUND_DECODE' && forSource) {
            void this.decodeInBrowser(data);
        } else if (data.type === 'BUNDLE_SOUND_SOURCE' && forSource) {
            this.loadingSource = false;
            this.source = data.error ? null : data;
            this.sourceError = data.error ? window._t('sound_replacer_bad_source', data.name) : '';
            this.sync();
        } else if (data.type === 'BUNDLE_SOUND_PROGRESS' && forRun) {
            this.showProgress(data.done, data.total);
        } else if (data.type === 'BUNDLE_SOUND_RESULT' && forRun) {
            this.finish(data);
        }
    }

    async decodeInBrowser(data) {
        let wav = '';
        try {
            wav = await decodeToWavBase64(`https://f76manager.app/${data.audioUrl}`);
        } catch (_) {
            // An empty result tells the host the file is unreadable.
        }
        if (data.requestId !== this.sourceRequestId) return;
        this.post({ type: 'BUNDLE_SOUND_DECODED', requestId: data.requestId, name: data.name, wav });
    }

    finish(data) {
        this.running = false;
        this.runRequestId = 0;
        const files = Array.isArray(data.files) ? data.files : [];
        this.close();
        if (this.runMode === 'volume') {
            files.forEach(file => this.volumeBases.set(file.source, this.runSources.get(file.path) || ''));
        }
        if (files.length > 0) this.manager.applySoundReplacements(this.archiveKey, files);

        const t = window._t;
        const count = files.length.toLocaleString();
        if (files.length === 0) {
            this.manager.showStatus('error', t('sound_replacer_failed', data.error || ''));
        } else if (data.failed > 0) {
            this.manager.showStatus('warning', t('sound_replacer_partial', count, data.failed.toLocaleString(), data.error || ''));
        } else {
            this.manager.showStatus('success', t(TEXT[this.runMode].done, count));
        }
    }
}
