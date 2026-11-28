let _confirmPendingResolve = null;
let _confirmCleanup = null;

function _escapeConfirmHtml(value) {
    return String(value ?? '')
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;');
}

function _formatConfirmMessageHtml(message) {
    const raw = String(message ?? '');
    const re = /["'«「]([^"'»」]+)["'»」]/g;
    let last = 0;
    let match;
    const parts = [];
    while ((match = re.exec(raw)) !== null) {
        if (match.index > last) {
            parts.push(_escapeConfirmHtml(raw.slice(last, match.index)));
        }
        parts.push(`<code>${_escapeConfirmHtml(match[1])}</code>`);
        last = match.index + match[0].length;
    }
    if (last < raw.length) {
        parts.push(_escapeConfirmHtml(raw.slice(last)));
    }
    return parts.join('').replace(/\n/g, '<br>');
}

function _normalizeChoices(choices) {
    if (!Array.isArray(choices) || choices.length === 0) return [];
    return choices.map((c) => {
        if (c == null) return null;
        if (typeof c === 'string' || typeof c === 'number') {
            const v = String(c);
            return { value: v, label: v };
        }
        const value = String(c.value ?? c.id ?? c.key ?? '');
        if (!value) return null;
        return { value, label: String(c.label ?? c.name ?? value) };
    }).filter(Boolean);
}

export function dismissAppConfirm(result = false) {
    const pending = _confirmPendingResolve;
    const cleanup = _confirmCleanup;
    _confirmPendingResolve = null;
    _confirmCleanup = null;
    try { cleanup?.(); } catch (_) { }
    const overlay = document.getElementById('confirm-modal');
    if (overlay) overlay.classList.remove('active', 'confirm-modal--compact');
    const altBtn = document.getElementById('confirm-alt');
    if (altBtn) altBtn.hidden = true;
    const promptClear = document.getElementById('confirm-prompt-clear');
    if (promptClear) promptClear.hidden = true;
    const promptSelect = document.getElementById('confirm-prompt-select');
    if (promptSelect) {
        promptSelect.hidden = true;
        promptSelect.innerHTML = '';
    }
    if (pending) {
        try { pending(result); } catch (_) { }
    }
}

export function appConfirm(options = {}) {
    return new Promise((resolve) => {
        const overlay = document.getElementById('confirm-modal');
        const titleEl = document.getElementById('confirm-title');
        const msgEl = document.getElementById('confirm-message');
        const iconEl = document.getElementById('confirm-icon');
        const okBtn = document.getElementById('confirm-ok');
        const cancelBtn = document.getElementById('confirm-cancel');
        const altBtn = document.getElementById('confirm-alt');
        const closeTopBtn = document.getElementById('confirm-close-top');
        const promptWrap = document.getElementById('confirm-prompt-wrap');
        const promptInput = document.getElementById('confirm-prompt-input');
        const promptClear = document.getElementById('confirm-prompt-clear');
        const promptLabel = document.getElementById('confirm-prompt-label');
        const promptSelect = document.getElementById('confirm-prompt-select');
        const promptField = promptWrap?.querySelector('.confirm-prompt-field');
        if (!overlay || !titleEl || !msgEl || !okBtn || !cancelBtn) {
            console.warn('[appConfirm] #confirm-modal elements missing');
            resolve(false);
            return;
        }

        dismissAppConfirm(false);

        const t = window._t;
        const isDanger = !!options.danger;
        const choiceList = _normalizeChoices(options.choices);
        const isChoice = choiceList.length > 0;
        const isPrompt = !!options.prompt || isChoice;
        overlay.classList.toggle('confirm-modal--compact', !!options.compact);
        titleEl.textContent = options.title ?? 'Confirmation';
        msgEl.innerHTML = _formatConfirmMessageHtml(options.message ?? '');
        msgEl.style.whiteSpace = 'normal';
        msgEl.hidden = isPrompt && !options.message;

        const syncPromptClear = () => {
            if (promptClear) promptClear.hidden = !isPrompt || isChoice || !promptInput?.value;
        };

        if (promptWrap && promptInput) {
            if (isPrompt) {
                promptWrap.hidden = false;
                if (promptLabel) {
                    promptLabel.textContent = options.promptLabel || '';
                    promptLabel.hidden = !options.promptLabel;
                    promptLabel.setAttribute('for', isChoice ? 'confirm-prompt-select' : 'confirm-prompt-input');
                }
                if (isChoice && promptSelect) {
                    if (promptField) promptField.hidden = true;
                    promptInput.value = '';
                    promptSelect.hidden = false;
                    promptSelect.innerHTML = choiceList.map((c) =>
                        `<option value="${_escapeConfirmHtml(c.value)}">${_escapeConfirmHtml(c.label)}</option>`
                    ).join('');
                    const def = options.defaultValue != null ? String(options.defaultValue) : choiceList[0].value;
                    promptSelect.value = choiceList.some((c) => c.value === def) ? def : choiceList[0].value;
                } else {
                    if (promptField) promptField.hidden = false;
                    if (promptSelect) {
                        promptSelect.hidden = true;
                        promptSelect.innerHTML = '';
                    }
                    promptInput.value = options.defaultValue ?? '';
                    promptInput.placeholder = options.placeholder ?? '';
                    promptInput.maxLength = options.maxLength || 120;
                }
            } else {
                promptWrap.hidden = true;
                promptInput.value = '';
                if (promptField) promptField.hidden = false;
                if (promptSelect) {
                    promptSelect.hidden = true;
                    promptSelect.innerHTML = '';
                }
            }
            syncPromptClear();
        }

        okBtn.textContent = options.okText ?? options.confirmLabel ?? 'OK';
        cancelBtn.textContent = options.cancelText ?? options.cancelLabel
            ?? (typeof t === 'function' ? t('cancel') : 'Cancel');
        if (closeTopBtn) {
            closeTopBtn.setAttribute('aria-label', cancelBtn.textContent);
        }
        const hasAlt = !!(altBtn && options.altText && !isPrompt);
        if (altBtn) {
            altBtn.hidden = !hasAlt;
            altBtn.textContent = hasAlt ? options.altText : '';
        }

        if (iconEl) {
            iconEl.setAttribute('data-lucide', isDanger ? 'trash-2' : (isPrompt ? 'pencil' : 'help-circle'));
        }

        const previousFocus = document.activeElement;

        const cleanupListeners = () => {
            okBtn.removeEventListener('click', onOk);
            cancelBtn.removeEventListener('click', onCancel);
            if (altBtn) altBtn.removeEventListener('click', onAlt);
            if (closeTopBtn) closeTopBtn.removeEventListener('click', onCancel);
            overlay.removeEventListener('click', onOverlayClick);
            document.removeEventListener('keydown', onKeydown);
            if (promptInput) {
                promptInput.removeEventListener('keydown', onPromptKeydown);
                promptInput.removeEventListener('input', onPromptInput);
            }
            if (promptClear) promptClear.removeEventListener('click', onClear);
        };

        const finish = (value) => {
            if (_confirmPendingResolve !== resolve) return;
            _confirmPendingResolve = null;
            _confirmCleanup = null;
            overlay.classList.remove('active', 'confirm-modal--compact');
            if (promptWrap) promptWrap.hidden = true;
            if (promptField) promptField.hidden = false;
            if (promptSelect) {
                promptSelect.hidden = true;
                promptSelect.innerHTML = '';
            }
            if (msgEl) msgEl.hidden = false;
            if (altBtn) altBtn.hidden = true;
            if (promptClear) promptClear.hidden = true;
            cleanupListeners();
            resolve(value);
            try {
                if (previousFocus && typeof previousFocus.focus === 'function') {
                    previousFocus.focus();
                }
            } catch (_) { }
        };

        const onOk = () => {
            if (isPrompt) {
                if (isChoice) {
                    const raw = (promptSelect?.value ?? '').trim();
                    if (!raw) {
                        try { promptSelect?.focus(); } catch (_) { }
                        return;
                    }
                    finish(raw);
                    return;
                }
                const raw = (promptInput?.value ?? '').trim();
                if (!raw) {
                    try { promptInput?.focus(); } catch (_) { }
                    return;
                }
                finish(raw);
                return;
            }
            finish(true);
        };
        const onCancel = () => finish(isPrompt ? null : false);
        const onAlt = () => finish('alt');
        const onOverlayClick = (e) => {
            if (e.target === overlay) finish(isPrompt ? null : false);
        };
        const onKeydown = (e) => {
            if (e.key === 'Escape') {
                e.preventDefault();
                finish(isPrompt ? null : false);
            }
        };
        const onPromptKeydown = (e) => {
            if (e.key === 'Enter') {
                e.preventDefault();
                onOk();
            }
        };
        const onPromptInput = () => syncPromptClear();
        const onClear = (e) => {
            e.preventDefault();
            if (!promptInput) return;
            promptInput.value = '';
            syncPromptClear();
            try { promptInput.focus(); } catch (_) { }
        };

        _confirmPendingResolve = resolve;
        _confirmCleanup = cleanupListeners;

        okBtn.addEventListener('click', onOk);
        cancelBtn.addEventListener('click', onCancel);
        if (hasAlt) altBtn.addEventListener('click', onAlt);
        if (closeTopBtn) closeTopBtn.addEventListener('click', onCancel);
        overlay.addEventListener('click', onOverlayClick);
        document.addEventListener('keydown', onKeydown);
        if (isPrompt && !isChoice && promptInput) {
            promptInput.addEventListener('keydown', onPromptKeydown);
            promptInput.addEventListener('input', onPromptInput);
        }
        if (isPrompt && promptClear) promptClear.addEventListener('click', onClear);

        overlay.classList.add('active');
        if (window.lucide) {
            try {
                if (iconEl) {
                    iconEl.parentElement?.querySelectorAll('svg').forEach((s) => s.remove());
                }
                window.lucide.createIcons({ nodes: [overlay] });
            } catch (_) { }
        }
        try {
            if (isPrompt && isChoice && promptSelect) {
                promptSelect.focus();
            } else if (isPrompt && promptInput) {
                promptInput.focus();
                promptInput.select();
            } else {
                okBtn.focus();
            }
        } catch (_) { }
    });
}

export function appPrompt(options = {}) {
    return appConfirm({
        ...options,
        prompt: true,
        title: options.title ?? (typeof window._t === 'function' ? window._t('new_preset') : 'Name'),
        message: options.message ?? '',
        okText: options.okText ?? (typeof window._t === 'function' ? window._t('ok') || 'OK' : 'OK'),
        cancelText: options.cancelText ?? (typeof window._t === 'function' ? window._t('cancel') : 'Cancel')
    });
}

export function installAppConfirmGlobals() {
    window.appConfirm = appConfirm;
    window.appPrompt = appPrompt;
    window.dismissAppConfirm = () => dismissAppConfirm(false);
}
