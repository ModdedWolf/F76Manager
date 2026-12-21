import { isReplaceableSound } from './SoundReplacer.js';
import { isEditableAnimation } from './AnimationStudio.js';
import { escapeHtml, escapeAttr, escapeJsSingleQuoted } from '../utils/htmlSafe.js';
import { renderBa2TextView } from './Ba2TextEditor.js';

function previewNoneMessage(error) {
    if (error === 'unsupported') return window._t('preview_unsupported_format');
    if (error === 'hkx_behavior') return window._t('preview_hkx_behavior');
    if (error === 'hkx_character') return window._t('preview_hkx_character');
    if (error === 'hkx_project') return window._t('preview_hkx_project');
    if (error === 'hkx_not_clip') return window._t('preview_hkx_not_clip');
    if (error === 'hkx_no_skeleton') return window._t('preview_hkx_no_skeleton');
    if (error === 'not_swf' || error === 'swf_parse' || error === 'swf_decompress') return window._t('preview_swf_failed');
    return window._t('preview_unavailable');
}

function formatBa2Size(bytes) {
    const n = Number(bytes) || 0;
    if (n < 1024) return `${n} B`;
    if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
    return `${(n / (1024 * 1024)).toFixed(1)} MB`;
}

function formatTreeFileSize(manager, file, replacement, isAddition) {
    const overlaySize = replacement ? manager.getOverlaySourceSize(replacement) : undefined;
    if (overlaySize) return formatBa2Size(overlaySize);
    if (isAddition && !file.size) return '—';
    return formatBa2Size(file.size);
}

function normalizeBa2InternalPath(path) {
    return String(path || '').replace(/\\/g, '/').toLowerCase();
}

function collectNodeFilePaths(node, folderPath, out = []) {
    for (const file of node.files) {
        out.push(normalizeBa2InternalPath(file.fullPath));
    }
    for (const key of Object.keys(node.folders)) {
        const childPath = folderPath ? `${folderPath}/${key}` : key;
        collectNodeFilePaths(node.folders[key], childPath, out);
    }
    return out;
}

function annotateTreeFileCounts(node) {
    let total = node.files.reduce((n, file) => n + (file.added ? 0 : 1), 0);
    for (const key of Object.keys(node.folders)) {
        total += annotateTreeFileCounts(node.folders[key]);
    }
    node.totalFiles = total;
    return total;
}

function countSelectedInNode(node, selectedSet) {
    let count = 0;
    for (const file of node.files) {
        if (file.added) continue;
        if (selectedSet.has(normalizeBa2InternalPath(file.fullPath))) count++;
    }
    for (const key of Object.keys(node.folders)) {
        count += countSelectedInNode(node.folders[key], selectedSet);
    }
    return count;
}

function getFolderCheckStateFromCounts(total, selected) {
    if (!total) return { checked: false, indeterminate: false };
    if (selected === 0) return { checked: false, indeterminate: false };
    if (selected === total) return { checked: true, indeterminate: false };
    return { checked: false, indeterminate: true };
}

function getFolderCheckState(selectedSet, filePaths) {
    return getFolderCheckStateFromCounts(filePaths.length, countSelectedPaths(selectedSet, filePaths));
}

function countSelectedPaths(selectedSet, filePaths) {
    let selected = 0;
    for (const p of filePaths) {
        if (selectedSet.has(p)) selected++;
    }
    return selected;
}

function getFileEntryEmptyMessage(manager) {
    const stagedBa2s = manager.getStagedBa2Sources();
    if (
        stagedBa2s.length === 0
        && manager.selectedFolders.size > 0
        && manager.selectedMods.size === 0
        && manager.externalFiles.size === 0
    ) {
        return window._t('file_entry_folders_only');
    }
    return window._t('file_entry_expand_ba2');
}

function getOverlayBadgeHtml(manager, archivePath) {
    const key = manager.normalizeArchiveKey(archivePath);
    const { replaced, added } = manager.getOverlayCounts(key);
    let html = '';
    if (replaced > 0) {
        html += `<div class="staged-partial-badge staged-replaced-badge">${escapeHtml(window._t('bundle_replaced_count', replaced))}</div>`;
    }
    if (added > 0) {
        html += `<div class="staged-partial-badge staged-replaced-badge staged-added-badge">${escapeHtml(window._t('bundle_added_count', added))}</div>`;
    }
    return html;
}

function getStagedPartialBadge(manager, archivePath) {
    const key = manager.normalizeArchiveKey(archivePath);
    const overlayBadge = getOverlayBadgeHtml(manager, archivePath);
    const total = manager.ba2TotalPaths.get(key);
    if (!total) return overlayBadge;
    const selected = manager.getSelectedCount(key);
    if (selected >= total) return overlayBadge;
    return `<div class="staged-partial-badge">${escapeHtml(window._t('staged_partial_files', selected, total))}</div>${overlayBadge}`;
}

function buildTreeFromEntries(entries) {
    const root = { folders: {}, files: [] };
    for (const entry of entries) {
        const fullPath = String(entry.path || '');
        const parts = fullPath.split('/').filter(Boolean);
        if (parts.length === 0) continue;
        let node = root;
        for (let i = 0; i < parts.length - 1; i++) {
            const seg = parts[i];
            if (!node.folders[seg]) node.folders[seg] = { folders: {}, files: [] };
            node = node.folders[seg];
        }
        node.files.push({
            name: parts[parts.length - 1],
            size: entry.unpackedSize,
            fullPath,
            added: Boolean(entry.added)
        });
    }
    annotateTreeFileCounts(root);
    return root;
}

function pathMatchesFilter(fullPath, filter) {
    if (!filter) return true;
    return fullPath.toLowerCase().includes(filter.toLowerCase());
}

function renderTreeNode(node, folderPath, manager, depth = 0, readOnly = false) {
    const filter = manager.inspectorFilter || '';
    const expanded = manager.inspectorExpandedDirs || new Set();
    const archiveKey = readOnly ? '' : manager.getArchiveSelectionKey();
    const selectedSet = readOnly ? new Set() : manager.getSelectionForArchive(archiveKey);
    const folderKeys = Object.keys(node.folders).sort((a, b) => a.localeCompare(b));
    const files = [...node.files].sort((a, b) => a.name.localeCompare(b.name));
    const pad = 8 + depth * 14;

    let html = '';

    for (const key of folderKeys) {
        const child = node.folders[key];
        const childPath = folderPath ? `${folderPath}/${key}` : key;
        const isExpanded = expanded.has(childPath);
        let childHtml = '';
        if (isExpanded || filter) {
            childHtml = renderTreeNode(child, childPath, manager, depth + 1, readOnly);
            if (!childHtml && filter) continue;
        }

        const totalFiles = child.totalFiles ?? 0;
        const selectedCount = countSelectedInNode(child, selectedSet);
        const folderState = getFolderCheckStateFromCounts(totalFiles, selectedCount);
        const folderCheckHtml = readOnly ? '' : `
                    <input type="checkbox" class="ba2-tree-check ba2-tree-folder-check"
                        data-check-type="folder"
                        data-folder-path="${escapeAttr(childPath)}"
                        ${folderState.checked ? 'checked' : ''}
                        ${folderState.indeterminate ? 'data-indeterminate="true"' : ''}>`;
        html += `
            <div class="ba2-tree-folder${isExpanded ? ' ba2-tree-folder--expanded' : ''}" data-folder-path="${escapeAttr(childPath)}">
                <div class="ba2-tree-row ba2-tree-folder-row${readOnly ? ' ba2-tree-row--readonly' : ''}" style="padding-left: ${pad}px">
                    ${folderCheckHtml}
                    <button type="button" class="ba2-tree-folder-btn" data-folder-path="${escapeAttr(childPath)}">
                        <i data-lucide="chevron-right" class="ba2-tree-chevron"></i>
                        <i data-lucide="folder" class="ba2-tree-folder-icon"></i>
                        <span>${escapeHtml(key)}</span>
                    </button>
                </div>
                ${isExpanded ? `<div class="ba2-tree-children">${childHtml}</div>` : ''}
            </div>
        `;
    }

    const folderOverrides = !readOnly && manager.inspectedBa2Path && manager.selectedFolders.size > 0
        ? manager.getFolderOverrides()
        : null;

    for (const file of files) {
        if (!pathMatchesFilter(file.fullPath, filter)) continue;
        const normPath = normalizeBa2InternalPath(file.fullPath);
        const replacement = readOnly ? '' : manager.getReplacement(archiveKey, normPath);
        const isAddition = Boolean(file.added) || (!!replacement && manager.isOverlayAddition(archiveKey, normPath));
        const overridingFolder = !replacement && !isAddition && folderOverrides ? folderOverrides.get(normPath) || '' : '';
        const isChecked = selectedSet.has(normPath) || Boolean(replacement) || isAddition;
        const fileCheckHtml = readOnly ? '' : `
                <input type="checkbox" class="ba2-tree-check ba2-tree-file-check"
                    data-check-type="file"
                    data-file-path="${escapeAttr(normPath)}"
                    ${isChecked ? 'checked' : ''}
                    ${replacement || isAddition ? 'disabled' : ''}>`;
        const isPreviewing = !readOnly && manager.previewPath === normPath;
        let overlayTitle = '';
        let overlayBadgeLabel = '';
        if (isAddition && replacement) {
            overlayTitle = window._t('bundle_added_from', replacement);
            overlayBadgeLabel = window._t('bundle_added_badge');
        } else if (replacement) {
            overlayTitle = window._t('bundle_replaced_from', replacement);
            overlayBadgeLabel = window._t('bundle_replaced_badge');
        } else if (overridingFolder) {
            overlayTitle = window._t('bundle_overridden_by_folder', overridingFolder);
            overlayBadgeLabel = window._t('bundle_replaced_badge');
        }
        const overlayBadge = overlayTitle
            ? `<span class="ba2-tree-replaced-badge${isAddition ? ' ba2-tree-added-badge' : ''}" title="${escapeAttr(overlayTitle)}">${escapeHtml(overlayBadgeLabel)}</span>`
            : '';
        html += `
            <div class="ba2-tree-row ba2-tree-file${readOnly ? ' ba2-tree-row--readonly' : ''}${isPreviewing ? ' ba2-tree-file--previewing' : ''}${overlayTitle ? ' ba2-tree-file--replaced' : ''}${isAddition ? ' ba2-tree-file--added' : ''}" data-preview-path="${escapeAttr(normPath)}" style="padding-left: ${pad}px">
                ${fileCheckHtml}
                <i data-lucide="${fileIconName(file.name)}" class="ba2-tree-file-icon"></i>
                <span class="ba2-tree-file-name">${escapeHtml(file.name)}</span>
                ${overlayBadge}
                <span class="ba2-tree-file-size">${escapeHtml(formatTreeFileSize(manager, file, replacement, isAddition))}</span>
            </div>
        `;
    }

    return html;
}

function renderStagedRootsHtml(manager) {
    const activeKey = manager.inspectedBa2Path
        ? manager.normalizeArchiveKey(manager.inspectedBa2Path)
        : '';
    let html = '';

    for (const m of manager.selectedMods) {
        const inspectPath = manager.resolveArchivePath(m);
        const key = manager.normalizeArchiveKey(inspectPath);
        if (activeKey && key === activeKey && manager.inspectedBa2Path) continue;
        const activeClass = activeKey && key === activeKey ? ' file-entry-staged-item--active' : '';
        const partialBadge = getStagedPartialBadge(manager, inspectPath);
        html += `
            <div class="file-entry-staged-item file-entry-staged-ba2 bundle-staged-item bundle-staged-item--internal staged-item staged-item-internal${activeClass}" data-path="${escapeAttr(inspectPath)}">
                <i data-lucide="package" class="bundle-staged-icon"></i>
                <div class="bundle-staged-item-body">
                    <div class="bundle-staged-item-name">${escapeHtml(m.split('/').pop())}</div>
                    <div class="bundle-staged-item-meta">${window._t('internal_mod')}</div>
                    ${partialBadge}
                </div>
                <button class="btn-icon small btn-remove-staged" data-name="${escapeAttr(m)}" data-type="internal" title="${escapeAttr(window._t('remove_button'))}">
                    <i data-lucide="x"></i>
                </button>
            </div>
        `;
    }

    for (const f of manager.externalFiles) {
        const key = manager.normalizeArchiveKey(f);
        if (activeKey && key === activeKey && manager.inspectedBa2Path) continue;
        const activeClass = activeKey && key === activeKey ? ' file-entry-staged-item--active' : '';
        const partialBadge = getStagedPartialBadge(manager, f);
        html += `
            <div class="file-entry-staged-item file-entry-staged-ba2 bundle-staged-item bundle-staged-item--external staged-item staged-item-external${activeClass}" data-path="${escapeAttr(f)}">
                <i data-lucide="file-archive" class="bundle-staged-icon"></i>
                <div class="bundle-staged-item-body">
                    <div class="bundle-staged-item-name">${escapeHtml(f.split(/[\\/]/).pop())}</div>
                    <div class="bundle-staged-item-meta bundle-staged-item-meta--external">${escapeHtml(f)}</div>
                    ${partialBadge}
                </div>
                <button class="btn-icon small btn-remove-staged" data-name="${escapeAttr(f)}" data-type="external" title="${escapeAttr(window._t('remove_button'))}">
                    <i data-lucide="x"></i>
                </button>
            </div>
        `;
    }

    const activeFolderKey = manager.inspectedFolderPath
        ? manager.normalizeFolderKey(manager.inspectedFolderPath)
        : '';

    for (const f of manager.selectedFolders) {
        const folderKey = manager.normalizeFolderKey(f);
        if (activeFolderKey && folderKey === activeFolderKey && manager.inspectedFolderPath) continue;
        const activeClass = activeFolderKey && folderKey === activeFolderKey ? ' file-entry-staged-item--active' : '';
        const folderTotal = manager.ba2TotalPaths.get(folderKey);
        let folderPartialBadge = '';
        if (folderTotal) {
            const folderSelected = manager.getSelectedCount(folderKey);
            if (folderSelected < folderTotal) {
                folderPartialBadge = `<div class="staged-partial-badge">${escapeHtml(window._t('staged_partial_files', folderSelected, folderTotal))}</div>`;
            }
        }
        html += `
            <div class="file-entry-staged-item file-entry-staged-folder bundle-staged-item bundle-staged-item--folder staged-item${activeClass}" data-path="${escapeAttr(f)}">
                <i data-lucide="folder" class="bundle-staged-icon"></i>
                <div class="bundle-staged-item-body">
                    <div class="bundle-staged-item-name">${escapeHtml(f.split(/[\\/]/).pop() || f)}</div>
                    <div class="bundle-staged-item-meta">${window._t('staged_folder')}</div>
                    ${folderPartialBadge}${getOverlayBadgeHtml(manager, f)}
                </div>
                <button class="btn-icon small btn-remove-staged" data-name="${escapeAttr(f)}" data-type="folder" title="${escapeAttr(window._t('remove_button'))}">
                    <i data-lucide="x"></i>
                </button>
            </div>
        `;
    }

    return html;
}

function getInspectorCountLabel(manager) {
    const key = manager.getArchiveSelectionKey();
    if (!key) return '';
    const hasFilter = Boolean(manager.inspectorFilter);
    const selectedCount = hasFilter
        ? manager.getFilteredSelectedCount(key)
        : manager.getSelectedCount(key);
    const totalCount = hasFilter
        ? manager.getFilteredEntryCount()
        : (manager.ba2TotalPaths.get(key) || manager.inspectorFileCount || 0);
    if (!totalCount) return '';
    return hasFilter
        ? window._t('inspector_selected_count_filtered', selectedCount, totalCount)
        : window._t('inspector_selected_count', selectedCount, totalCount);
}

function renderExplorerTreeHtml(manager) {
    return buildBa2ExplorerTreeHtml(manager, { unified: true });
}

function renderInspectorPathFooter(manager) {
    const pathDisplay = manager.inspectedFolderPath
        || (manager.inspectedBa2Path
            ? (manager.inspectedResolvedPath || manager.resolveArchivePath(manager.inspectedBa2Path))
            : '');
    if (!pathDisplay) return '';
    return `<div class="bundle-path-bar" title="${escapeAttr(pathDisplay)}">${escapeHtml(pathDisplay)}</div>`;
}

function renderInspectorToolbar(manager) {
    if (manager.inspectedFolderPath) {
        const filterValue = escapeAttr(manager.inspectorFilter || '');
        const countLabel = getInspectorCountLabel(manager);

        return `
        <div class="bundle-inspector-pathbar">
            <div class="search-box bundle-inspector-search-wrap">
                <i data-lucide="search"></i>
                <input type="text" id="ba2-inspector-filter" class="bundle-field" placeholder="${escapeHtml(window._t('inspector_search_placeholder'))}" value="${filterValue}">
                <button type="button" class="search-clear" id="ba2-inspector-filter-clear" title="${escapeAttr(window._t('clear_search'))}" aria-label="${escapeAttr(window._t('clear_search'))}" ${manager.inspectorFilter ? '' : 'hidden'}>
                    <i data-lucide="x"></i>
                </button>
            </div>
            <div class="bundle-inspector-pathbar-meta">
                <span id="ba2-inspector-count">${escapeHtml(countLabel)}</span>
            </div>
            <div class="bundle-inspector-pathbar-actions">
                <button type="button" class="bundle-text-btn" id="btn-inspector-select-all">${window._t('inspector_select_all')}</button>
                <button type="button" class="bundle-text-btn" id="btn-inspector-deselect-all">${window._t('inspector_deselect_all')}</button>
                ${manager.hasSounds() ? `<button type="button" class="bundle-text-btn" id="btn-inspector-sounds">${window._t('sound_replacer_title')}</button>` : ''}
                ${manager.hasAnimations() ? `<button type="button" class="bundle-text-btn" id="btn-inspector-anims">${escapeHtml(window._t('anim_studio_title'))}</button>` : ''}
            </div>
        </div>
    `;
    }

    const stagedSources = manager.getStagedBa2Sources();
    const stagedOptions = stagedSources.map(src => `
        <option value="${escapeAttr(src.inspectPath)}" ${manager.normalizeArchiveKey(src.inspectPath) === manager.normalizeArchiveKey(manager.inspectedBa2Path) ? 'selected' : ''}>${escapeHtml(src.name)}</option>
    `).join('');
    const filterValue = escapeAttr(manager.inspectorFilter || '');
    const archiveKey = manager.getArchiveSelectionKey();
    const canExtract = archiveKey && manager.getEffectiveSelectionPaths(archiveKey).length > 0;
    const countLabel = getInspectorCountLabel(manager);
    const showStagedSwitcher = stagedSources.length >= 2;

    return `
        <div class="bundle-inspector-pathbar">
            ${showStagedSwitcher ? `
                <select id="bundle-staged-ba2-select" class="bundle-field bundle-staged-ba2-select" title="${escapeAttr(window._t('staged_items', stagedSources.length))}">
                    ${stagedOptions}
                </select>
            ` : ''}
            <div class="search-box bundle-inspector-search-wrap">
                <i data-lucide="search"></i>
                <input type="text" id="ba2-inspector-filter" class="bundle-field" placeholder="${escapeHtml(window._t('inspector_search_placeholder'))}" value="${filterValue}">
                <button type="button" class="search-clear" id="ba2-inspector-filter-clear" title="${escapeAttr(window._t('clear_search'))}" aria-label="${escapeAttr(window._t('clear_search'))}" ${manager.inspectorFilter ? '' : 'hidden'}>
                    <i data-lucide="x"></i>
                </button>
            </div>
            <div class="bundle-inspector-pathbar-meta">
                ${manager.inspectorArchiveType ? `<span>${escapeHtml(manager.inspectorArchiveType)}</span>` : ''}
                <span id="ba2-inspector-count">${escapeHtml(countLabel)}</span>
            </div>
            <div class="bundle-inspector-pathbar-actions">
                <button type="button" class="bundle-text-btn" id="btn-inspector-select-all">${window._t('inspector_select_all')}</button>
                <button type="button" class="bundle-text-btn" id="btn-inspector-deselect-all">${window._t('inspector_deselect_all')}</button>
                ${manager.hasSounds() ? `<button type="button" class="bundle-text-btn" id="btn-inspector-sounds">${window._t('sound_replacer_title')}</button>` : ''}
                ${manager.hasAnimations() ? `<button type="button" class="bundle-text-btn" id="btn-inspector-anims">${escapeHtml(window._t('anim_studio_title'))}</button>` : ''}
                <button type="button" class="bundle-text-btn" id="btn-inspector-isolate" ${canExtract ? '' : 'disabled'}>${window._t('bundle_add_to_bundle')}</button>
                <button type="button" class="bundle-text-btn" id="btn-inspector-extract" ${canExtract ? '' : 'disabled'}>${window._t('bundle_extract_to_folder')}</button>
            </div>
        </div>
    `;
}

function buildBa2ExplorerTreeHtml(manager, { unified = false } = {}) {
    const isFolderMode = Boolean(manager.inspectedFolderPath);
    const inspectedPath = isFolderMode ? manager.inspectedFolderPath : manager.inspectedBa2Path;

    if (manager.inspectorLoading) {
        return `<div class="ba2-explorer-empty">${escapeHtml(window._t('inspector_loading'))}</div>`;
    }
    if (!inspectedPath) {
        if (unified) return '';
        return `<div class="ba2-explorer-empty">${escapeHtml(getFileEntryEmptyMessage(manager))}</div>`;
    }
    const archiveKeyForOverlay = !isFolderMode ? manager.getArchiveSelectionKey() : '';
    const overlayAdditions = (!isFolderMode && archiveKeyForOverlay)
        ? manager.getOverlayAdditions(archiveKeyForOverlay)
        : [];
    if ((!manager.ba2Contents || manager.ba2Contents.length === 0) && overlayAdditions.length === 0) {
        const emptyMsg = isFolderMode ? window._t('inspector_folder_empty') : window._t('no_ba2_selected');
        return `<div class="ba2-explorer-empty">${escapeHtml(emptyMsg)}</div>`;
    }

    const filter = manager.inspectorFilter || '';
    let entries = Array.isArray(manager.ba2Contents) ? [...manager.ba2Contents] : [];
    if (overlayAdditions.length > 0) {
        const existing = new Set(entries.map(e => normalizeBa2InternalPath(e.path)));
        for (const { path } of overlayAdditions) {
            if (existing.has(path)) continue;
            entries.push({ path, unpackedSize: 0, added: true });
            existing.add(path);
        }
    }
    if (filter) {
        entries = entries.filter(e => pathMatchesFilter(String(e.path || ''), filter));
    }
    if (entries.length === 0) {
        return `<div class="ba2-explorer-empty">${escapeHtml(window._t('inspector_no_matches'))}</div>`;
    }

    const tree = buildTreeFromEntries(entries);
    const body = renderTreeNode(tree, '', manager, 1, false);
    if (!body) {
        return `<div class="ba2-explorer-empty">${escapeHtml(window._t('inspector_no_matches'))}</div>`;
    }

    const inspectedName = inspectedPath.split(/[\\/]/).pop();

    if (isFolderMode) {
        const folderKey = manager.getArchiveSelectionKey();
        const folderHasFilter = Boolean(manager.inspectorFilter);
        const folderTotal = folderHasFilter
            ? manager.getFilteredEntryCount()
            : (manager.ba2TotalPaths.get(folderKey) || entries.length);
        const folderSelected = folderHasFilter
            ? manager.getFilteredSelectedCount(folderKey)
            : manager.getSelectedCount(folderKey);
        const folderRootState = getFolderCheckStateFromCounts(folderTotal, folderSelected);
        return `
            <div class="ba2-file-entry ba2-file-entry--unified ba2-file-entry--folder">
                <div class="ba2-tree-row ba2-tree-archive-root" style="padding-left: 8px">
                    <input type="checkbox" class="ba2-tree-check ba2-tree-archive-root-check"
                        ${folderRootState.checked ? 'checked' : ''}
                        ${folderRootState.indeterminate ? 'data-indeterminate="true"' : ''}>
                    <i data-lucide="folder" class="ba2-tree-archive-icon"></i>
                    <span class="ba2-tree-archive-name">${escapeHtml(inspectedName)}</span>
                </div>
                <div class="ba2-tree-children">${body}</div>
            </div>
        `;
    }

    const archiveKey = manager.getArchiveSelectionKey();
    const hasFilter = Boolean(manager.inspectorFilter);
    const totalCount = hasFilter
        ? manager.getFilteredEntryCount()
        : (manager.ba2TotalPaths.get(archiveKey) || entries.length);
    const selectedCount = hasFilter
        ? manager.getFilteredSelectedCount(archiveKey)
        : manager.getSelectedCount(archiveKey);
    const rootState = getFolderCheckStateFromCounts(totalCount, selectedCount);

    if (unified) {
        return `
            <div class="ba2-file-entry ba2-file-entry--unified">
                <div class="ba2-tree-row ba2-tree-archive-root" style="padding-left: 8px">
                    <input type="checkbox" class="ba2-tree-check ba2-tree-archive-root-check"
                        ${rootState.checked ? 'checked' : ''}
                        ${rootState.indeterminate ? 'data-indeterminate="true"' : ''}>
                    <i data-lucide="file-archive" class="ba2-tree-archive-icon"></i>
                    <span class="ba2-tree-archive-name">${escapeHtml(inspectedName)}</span>
                </div>
                <div class="ba2-tree-children">${body}</div>
            </div>
        `;
    }

    return `
        <div class="ba2-file-entry">
            <div class="ba2-tree-row ba2-tree-archive-root" style="padding-left: 8px">
                <input type="checkbox" class="ba2-tree-check ba2-tree-archive-root-check"
                    ${rootState.checked ? 'checked' : ''}
                    ${rootState.indeterminate ? 'data-indeterminate="true"' : ''}>
                <i data-lucide="file-archive" class="ba2-tree-archive-icon"></i>
                <span class="ba2-tree-archive-name">${escapeHtml(inspectedName)}</span>
            </div>
            <div class="ba2-tree-children">${body}</div>
        </div>
    `;
}

function renderInspectorContent(manager) {
    const totalStaged = manager.selectedMods.size + manager.externalFiles.size + manager.selectedFolders.size;
    const stagedBa2s = manager.getStagedBa2Sources();

    if (totalStaged === 0) {
        return `
            <div class="file-entry-unified file-entry-unified--empty">
                <div class="file-entry-empty">
                    <i data-lucide="package-plus"></i>
                    <div class="file-entry-empty-title">${window._t('workspace_empty')}</div>
                    <div class="file-entry-empty-hint">${window._t('file_entry_drop_hint')}</div>
                </div>
            </div>
        `;
    }

    const isInspecting = Boolean(manager.inspectedBa2Path || manager.inspectedFolderPath);

    let inspectBlock = '';
    if (isInspecting) {
        inspectBlock = `
            <div class="ba2-inspector-split">
                <div class="ba2-explorer-tree">${buildBa2ExplorerTreeHtml(manager, { unified: true })}</div>
                ${renderPreviewPaneHtml(manager)}
            </div>
            <div id="ba2-audio-dock-slot">${renderAudioDockHtml(manager)}</div>
        `;
    } else if (stagedBa2s.length > 0) {
        inspectBlock = `
            <div class="file-entry-hint">${escapeHtml(window._t('file_entry_expand_ba2'))}</div>
        `;
    } else if (manager.selectedFolders.size > 0) {
        inspectBlock = `
            <div class="file-entry-hint">${escapeHtml(window._t('file_entry_expand_folder'))}</div>
        `;
    } else {
        inspectBlock = `
            <div class="file-entry-hint">${escapeHtml(window._t('file_entry_folders_only'))}</div>
        `;
    }

    const stagedRootsHtml = renderStagedRootsHtml(manager);

    return `
        <div class="file-entry-unified">
            ${stagedRootsHtml ? `<div class="file-entry-staged-roots">${stagedRootsHtml}</div>` : ''}
            <div class="file-entry-inspect">${inspectBlock}</div>
        </div>
    `;
}

function previewFileName(path) {
    const parts = String(path || '').split('/');
    return parts[parts.length - 1] || path;
}

const AUDIO_EXTENSIONS = new Set(['mp3', 'wav', 'ogg', 'flac', 'xwm', 'fuz']);

function fileIconName(fileName) {
    const ext = String(fileName || '').split('.').pop().toLowerCase();
    return AUDIO_EXTENSIONS.has(ext) ? 'file-audio' : 'file';
}

function formatAudioDuration(seconds) {
    const total = Math.max(0, Math.floor(Number(seconds) || 0));
    const m = Math.floor(total / 60);
    const s = total % 60;
    return `${m}:${String(s).padStart(2, '0')}`;
}

function formatSampleRate(hz) {
    if (!hz) return '';
    return hz >= 1000 ? `${(hz / 1000).toFixed(hz % 1000 === 0 ? 0 : 1)} kHz` : `${hz} Hz`;
}

function renderPreviewPaneHtml(manager) {
    const canExtract = Boolean(manager.inspectedBa2Path && manager.previewPath);
    const isAudioResult = manager.previewResult?.kind === 'audio';
    const isSwfResult = manager.previewResult?.kind === 'swf';
    const extractLabel = isSwfResult ? window._t('preview_extract_swf') : window._t('preview_extract_file');
    const extractTitle = isSwfResult ? window._t('preview_extract_swf_hint') : window._t('preview_extract_file');
    const extractBtn = canExtract && !isAudioResult
        ? `<button type="button" class="bundle-text-btn ba2-preview-extract" id="btn-preview-extract" title="${escapeAttr(extractTitle)}">${escapeHtml(extractLabel)}</button>`
        : '';

    let body;
    if (!manager.previewPath) {
        body = `<div class="ba2-preview-empty">${escapeHtml(window._t('preview_hint'))}</div>`;
    } else if (manager.previewLoading) {
        body = `
            <div class="ba2-preview-header">
                <div class="ba2-preview-name">${escapeHtml(previewFileName(manager.previewPath))}</div>
            </div>
            <div class="ba2-preview-empty">${escapeHtml(window._t('preview_loading'))}</div>
        `;
    } else if (manager.previewResult?.kind === 'image' && manager.previewResult.dataUrl) {
        const result = manager.previewResult;
        const meta = [];
        if (result.width && result.height) meta.push(`${result.width}×${result.height}`);
        if (result.format) meta.push(result.format);
        if (result.mips) meta.push(window._t('preview_mips', result.mips));
        if (result.size) meta.push(formatBa2Size(result.size));
        const small = result.width && result.height && Math.max(result.width, result.height) <= 256;
        body = `
            <div class="ba2-preview-header">
                <div class="ba2-preview-name">${escapeHtml(previewFileName(manager.previewPath))}</div>
                <div class="ba2-preview-meta">${escapeHtml(meta.join(' · '))}</div>
            </div>
            <div class="ba2-preview-stage${small ? ' ba2-preview-stage--small' : ''}"><img alt="" src="${escapeAttr(result.dataUrl)}"></div>
        `;
    } else if (manager.previewResult?.kind === 'audio') {
        body = renderAudioPreview(manager, manager.previewResult);
    } else if (manager.previewResult?.kind === 'material') {
        body = renderMaterialPreview(manager, manager.previewResult);
    } else if (manager.previewResult?.kind === 'hex') {
        body = renderHexPreview(manager, manager.previewResult);
    } else if (manager.previewResult?.kind === 'swf') {
        body = renderSwfPreview(manager, manager.previewResult);
    } else if (manager.previewResult?.kind === 'mesh') {
        body = renderMeshPreview(manager, manager.previewResult);
    } else if (manager.previewResult?.kind === 'text') {
        const result = manager.previewResult;
        body = renderBa2TextView({
            idPrefix: 'ba2-text-font',
            name: previewFileName(manager.previewPath),
            meta: formatBa2Size(result.size),
            text: result.text,
            truncated: result.truncated,
            showPopout: true
        });
    } else {
        const result = manager.previewResult;
        const meta = [];
        if (result?.format) meta.push(result.format);
        if (result?.width && result?.height) meta.push(`${result.width}×${result.height}`);
        if (result?.size) meta.push(formatBa2Size(result.size));
        const message = previewNoneMessage(result?.error);
        body = `
            <div class="ba2-preview-header">
                <div class="ba2-preview-name">${escapeHtml(previewFileName(manager.previewPath))}</div>
                ${meta.length ? `<div class="ba2-preview-meta">${escapeHtml(meta.join(' · '))}</div>` : ''}
            </div>
            <div class="ba2-preview-empty">${escapeHtml(message)}</div>
        `;
    }

    const isAudioPreview = isAudioResult || (manager.previewLoading && isAudioPath(manager.previewPath));
    const hidden = !manager.previewPath || (isAudioPreview && !manager._audioInfoOpen)
        ? ' ba2-preview-pane--hidden'
        : '';
    const popoutKind = !manager.previewLoading && ['mesh', 'image', 'swf'].includes(manager.previewResult?.kind);
    const popoutBtn = popoutKind
        ? `<button type="button" class="bundle-text-btn ba2-preview-popout" data-preview-popout>${escapeHtml(window._t('bundle_preview_popout'))}</button>`
        : '';
    return `
        <aside class="ba2-preview-pane${hidden}">
            ${body}
            ${popoutBtn || extractBtn ? `<div class="ba2-preview-footer">${popoutBtn}${extractBtn}</div>` : ''}
        </aside>
    `;
}

function renderAudioPreview(manager, result) {
    const audio = result.audio || {};
    const meta = [];
    if (audio.codec) meta.push(audio.codec);
    if (audio.sampleRate) meta.push(formatSampleRate(audio.sampleRate));
    if (audio.channels === 1) meta.push(window._t('preview_audio_mono'));
    else if (audio.channels === 2) meta.push(window._t('preview_audio_stereo'));
    else if (audio.channels) meta.push(window._t('preview_audio_channels', audio.channels));
    if (audio.duration) meta.push(formatAudioDuration(audio.duration));
    if (result.size) meta.push(formatBa2Size(result.size));

    const rows = [];
    if (audio.codec) rows.push([window._t('preview_audio_codec'), audio.codec]);
    if (audio.sampleRate) rows.push([window._t('preview_audio_sample_rate'), formatSampleRate(audio.sampleRate)]);
    if (audio.channels) rows.push([window._t('preview_audio_channels_label'),
        audio.channels === 1 ? window._t('preview_audio_mono')
            : audio.channels === 2 ? window._t('preview_audio_stereo')
            : String(audio.channels)]);
    if (audio.duration) rows.push([window._t('preview_audio_duration'), formatAudioDuration(audio.duration)]);
    if (result.size) rows.push([window._t('preview_audio_size'), formatBa2Size(result.size)]);
    const rowsHtml = rows.map(([label, value]) => `
            <div class="ba2-audio-row">
                <span class="ba2-audio-label">${escapeHtml(label)}</span>
                <span class="ba2-audio-value">${escapeHtml(String(value))}</span>
            </div>`).join('');
    const lip = audio.lipBytes
        ? `<div class="ba2-preview-note">${escapeHtml(window._t('preview_audio_lip', formatBa2Size(audio.lipBytes)))}</div>`
        : '';
    return `
        ${previewHeader(manager, meta.join(' · '))}
        ${rowsHtml ? `<div class="ba2-audio-info">${rowsHtml}</div>` : ''}
        ${lip}
        <div class="ba2-preview-audio-hint">${escapeHtml(window._t('preview_audio_space_hint'))}</div>
    `;
}

function isAudioPath(path) {
    const ext = String(path || '').split('.').pop().toLowerCase();
    return AUDIO_EXTENSIONS.has(ext);
}

function audioDockSubtitle(manager, audio) {
    const parts = [];
    const segments = String(manager.previewPath || '').split('/').filter(Boolean);
    if (segments.length > 1) parts.push(segments[segments.length - 2]);
    if (audio.codec) parts.push(audio.codec);
    if (audio.sampleRate) parts.push(formatSampleRate(audio.sampleRate));
    if (audio.channels === 1) parts.push(window._t('preview_audio_mono'));
    else if (audio.channels === 2) parts.push(window._t('preview_audio_stereo'));
    else if (audio.channels) parts.push(window._t('preview_audio_channels', audio.channels));
    if (audio.silent) parts.push(window._t('preview_audio_silent_label'));
    return parts.join(' • ');
}

function renderAudioDockHtml(manager) {
    const isAudio = manager.previewResult?.kind === 'audio';
    const isLoading = !isAudio && manager.previewLoading && isAudioPath(manager.previewPath);
    if (!isAudio && !isLoading) return '';

    const result = isAudio ? manager.previewResult : {};
    const audio = result.audio || {};
    const audioUrl = result.audioUrl ? `https://f76manager.app/${result.audioUrl}` : '';
    const totalLabel = audio.duration ? formatAudioDuration(audio.duration) : '0:00';
    const volumePercent = Math.round((manager._audioVolume ?? 1) * 100);
    const playLabel = window._t('preview_audio_play');
    const subtitle = isLoading ? window._t('preview_loading') : audioDockSubtitle(manager, audio);
    const disabled = isLoading ? 'disabled' : '';
    return `
        <div class="ba2-audio-dock${isLoading ? ' ba2-audio-dock--loading' : ''}">
            ${isAudio ? `<audio preload="metadata" class="ba2-preview-audio-hidden" id="ba2-preview-audio"
                data-audio-url="${escapeAttr(audioUrl)}"></audio>` : ''}
            <input type="range" class="ba2-audio-slider ba2-audio-seek" id="ba2-audio-seek"
                min="0" max="10000" value="0" step="1" style="--value: 0%" ${disabled}
                title="${escapeAttr(window._t('preview_audio_seek'))}" aria-label="${escapeAttr(window._t('preview_audio_seek'))}">
            <div class="ba2-audio-player" id="ba2-audio-player">
                <div class="ba2-audio-dock-info">
                    <div class="ba2-audio-dock-art"><i data-lucide="audio-lines"></i></div>
                    <div class="ba2-audio-dock-text">
                        <div class="ba2-audio-dock-name" title="${escapeAttr(manager.previewPath || '')}">${escapeHtml(previewFileName(manager.previewPath))}</div>
                        <div class="ba2-audio-dock-sub">${escapeHtml(subtitle)}</div>
                    </div>
                </div>
                <div class="ba2-audio-dock-controls">
                    <button type="button" class="ba2-audio-icon-btn" id="ba2-audio-prev"
                        title="${escapeAttr(window._t('preview_audio_prev'))}" aria-label="${escapeAttr(window._t('preview_audio_prev'))}">
                        <i data-lucide="skip-back"></i>
                    </button>
                    <button type="button" class="ba2-audio-play" id="ba2-audio-play" ${disabled}
                        title="${escapeAttr(window._t('preview_shortcut_space', playLabel))}" aria-label="${escapeAttr(playLabel)}">
                        <span id="ba2-audio-icon-play"><i data-lucide="play"></i></span>
                        <span id="ba2-audio-icon-pause" hidden><i data-lucide="pause"></i></span>
                    </button>
                    <button type="button" class="ba2-audio-icon-btn" id="ba2-audio-next"
                        title="${escapeAttr(window._t('preview_audio_next'))}" aria-label="${escapeAttr(window._t('preview_audio_next'))}">
                        <i data-lucide="skip-forward"></i>
                    </button>
                </div>
                <div class="ba2-audio-dock-right">
                    ${isReplaceableSound(manager.previewPath) ? `
                    <button type="button" class="ba2-audio-extract" id="ba2-audio-replace" ${disabled}
                        title="${escapeAttr(window._t('sound_replacer_menu_replace'))}" aria-label="${escapeAttr(window._t('sound_replacer_menu_replace'))}">
                        <i data-lucide="file-audio"></i><span class="ba2-audio-extract-label">${escapeHtml(window._t('sound_replacer_dock_replace'))}</span>
                    </button>
                    <button type="button" class="ba2-audio-extract" id="ba2-audio-silence" ${disabled}
                        title="${escapeAttr(window._t('sound_replacer_menu_silence'))}" aria-label="${escapeAttr(window._t('sound_replacer_menu_silence'))}">
                        <i data-lucide="volume-off"></i><span class="ba2-audio-extract-label">${escapeHtml(window._t('sound_replacer_dock_silence'))}</span>
                    </button>` : ''}
                    ${manager.inspectedBa2Path ? `<button type="button" class="ba2-audio-extract" id="ba2-audio-extract" ${disabled}
                        title="${escapeAttr(window._t('preview_extract_file'))}" aria-label="${escapeAttr(window._t('preview_extract_file'))}">
                        <i data-lucide="download"></i><span class="ba2-audio-extract-label">${escapeHtml(window._t('preview_extract_file'))}</span>
                    </button>` : ''}
                    <span class="ba2-audio-time" id="ba2-audio-time">0:00 / ${escapeHtml(totalLabel)}</span>
                    <button type="button" class="ba2-audio-icon-btn" id="ba2-audio-loop" ${disabled}
                        title="${escapeAttr(window._t('preview_audio_loop'))}" aria-label="${escapeAttr(window._t('preview_audio_loop'))}" aria-pressed="false">
                        <i data-lucide="repeat"></i>
                    </button>
                    <button type="button" class="ba2-audio-icon-btn${manager._audioInfoOpen ? ' ba2-audio-icon-btn--on' : ''}" id="ba2-audio-info"
                        title="${escapeAttr(window._t('preview_audio_info'))}" aria-label="${escapeAttr(window._t('preview_audio_info'))}" aria-pressed="${manager._audioInfoOpen ? 'true' : 'false'}">
                        <i data-lucide="info"></i>
                    </button>
                    <div class="ba2-audio-volume-group">
                        <button type="button" class="ba2-audio-icon-btn" id="ba2-audio-mute"
                            title="${escapeAttr(window._t('preview_audio_mute'))}" aria-label="${escapeAttr(window._t('preview_audio_mute'))}">
                            <span id="ba2-audio-icon-volume"><i data-lucide="volume-2"></i></span>
                            <span id="ba2-audio-icon-muted" hidden><i data-lucide="volume-x"></i></span>
                        </button>
                        <input type="range" class="ba2-audio-slider ba2-audio-volume" id="ba2-audio-volume"
                            min="0" max="100" value="${volumePercent}" step="1" style="--value: ${volumePercent}%"
                            title="${escapeAttr(window._t('preview_audio_volume'))}" aria-label="${escapeAttr(window._t('preview_audio_volume'))}">
                    </div>
                </div>
            </div>
        </div>
    `;
}

function previewHeader(manager, meta) {
    return `
        <div class="ba2-preview-header">
            <div class="ba2-preview-name">${escapeHtml(previewFileName(manager.previewPath))}</div>
            ${meta ? `<div class="ba2-preview-meta">${escapeHtml(meta)}</div>` : ''}
        </div>
    `;
}

function roleLabel(role) {
    const key = `preview_role_${role || 'texture'}`;
    const text = window._t(key);
    return text === key ? window._t('preview_role_texture') : text;
}

function renderMaterialPreview(manager, result) {
    const material = result.material || {};
    const textures = Array.isArray(material.textures) ? material.textures : [];
    const zoom = manager.previewMaterialZoom;
    if (zoom != null && textures[zoom]?.dataUrl) {
        const tex = textures[zoom];
        return `
            ${previewHeader(manager, roleLabel(tex.role))}
            <button type="button" class="bundle-text-btn" id="btn-preview-material-back">${escapeHtml(window._t('preview_material_back'))}</button>
            <div class="ba2-preview-stage"><img alt="" src="${escapeAttr(tex.dataUrl)}"></div>
            <div class="ba2-preview-note">${escapeHtml(tex.path || '')}</div>
        `;
    }

    const meta = [material.signature, material.version ? `v${material.version}` : ''].filter(Boolean).join(' ');
    const rows = textures.map((tex, index) => {
        const thumb = tex.dataUrl
            ? `<button type="button" class="ba2-material-thumb" data-material-texture="${index}"><img alt="" src="${escapeAttr(tex.dataUrl)}"></button>`
            : `<div class="ba2-material-thumb ba2-material-thumb--missing">${escapeHtml(window._t('preview_texture_missing'))}</div>`;
        const where = tex.found ? (tex.archive || '') : window._t('preview_texture_missing');
        return `
            <div class="ba2-material-row">
                ${thumb}
                <div class="ba2-material-copy">
                    <div class="ba2-material-role">${escapeHtml(roleLabel(tex.role))}</div>
                    <div class="ba2-material-path" title="${escapeAttr(tex.path || '')}">${escapeHtml(tex.path || '')}</div>
                    <div class="ba2-material-where">${escapeHtml(where)}</div>
                </div>
            </div>
        `;
    }).join('');
    const template = material.template
        ? `<div class="ba2-preview-note">${escapeHtml(material.template)}</div>`
        : '';
    return `
        ${previewHeader(manager, meta)}
        ${template}
        <div class="ba2-material-list">${rows || `<div class="ba2-preview-empty">${escapeHtml(window._t('preview_unavailable'))}</div>`}</div>
    `;
}

function renderHexPreview(manager, result) {
    const shown = Math.min(result.size || 0, 4096);
    const note = result.error === 'mesh_too_large'
        ? window._t('preview_mesh_too_large')
        : result.error === 'audio_decode_failed'
            ? window._t('preview_audio_decode_failed')
            : result.error === 'audio_codec_unsupported'
                ? window._t('preview_audio_codec_unsupported')
                : result.error === 'hkx_unsupported'
                    ? window._t('preview_hkx_unsupported')
                    : (result.error === 'not_swf' || result.error === 'swf_parse' || result.error === 'swf_decompress')
                        ? window._t('preview_swf_failed')
                        : window._t('preview_hex_note', formatBa2Size(shown), formatBa2Size(result.size));
    return `
        ${previewHeader(manager, formatBa2Size(result.size))}
        <div class="ba2-preview-note">${escapeHtml(note)}</div>
        <pre class="ba2-preview-text ba2-preview-hex">${escapeHtml(formatHexDump(result.hex))}</pre>
    `;
}

function renderSwfPreview(manager, result) {
    const swf = result.swf || {};
    const tab = manager.previewSwfTab || 'pictures';
    const images = Array.isArray(swf.images) ? swf.images : [];
    const scripts = Array.isArray(swf.scripts) ? swf.scripts : [];
    const texts = Array.isArray(swf.texts) ? swf.texts : [];
    const symbols = Array.isArray(swf.symbols) ? swf.symbols : [];
    const meta = [];
    if (swf.version) meta.push(`SWF ${swf.version}`);
    if (swf.stageWidth && swf.stageHeight) meta.push(`${swf.stageWidth}×${swf.stageHeight}`);
    if (swf.frameCount) meta.push(window._t('preview_swf_frames', swf.frameCount));
    if (result.size) meta.push(formatBa2Size(result.size));

    const tabBtn = (id, label) =>
        `<button type="button" class="bundle-text-btn ba2-swf-tab${tab === id ? ' ba2-swf-tab--on' : ''}" data-swf-tab="${id}">${escapeHtml(label)}</button>`;

    const tabs = `
        <div class="ba2-swf-tabs">
            ${tabBtn('pictures', window._t('preview_swf_pictures'))}
            ${tabBtn('code', window._t('preview_swf_code'))}
            ${tabBtn('text', window._t('preview_swf_text'))}
        </div>
    `;

    let content = '';
    if (tab === 'code') {
        const scriptIndex = Math.min(Math.max(0, Number(manager.previewSwfScriptIndex) || 0), Math.max(0, scripts.length - 1));
        const options = scripts.map((script, index) =>
            `<option value="${index}"${index === scriptIndex ? ' selected' : ''}>${escapeHtml(script.name || window._t('preview_swf_script', index + 1))}</option>`
        ).join('');
        const text = scripts[scriptIndex]?.text || window._t('preview_swf_no_code');
        const truncated = swf.truncated
            ? `<div class="ba2-preview-note">${escapeHtml(window._t('preview_swf_truncated'))}</div>`
            : '';
        content = `
            ${scripts.length > 1 ? `<select class="ba2-swf-script-select" id="ba2-swf-script-select">${options}</select>` : ''}
            ${truncated}
            <pre class="ba2-preview-text ba2-swf-code">${escapeHtml(text)}</pre>
        `;
    } else if (tab === 'text') {
        const textRows = texts.map(t => `<li>${escapeHtml(t)}</li>`).join('');
        const symbolRows = symbols.map(s => `<li>${escapeHtml(s)}</li>`).join('');
        content = `
            <div class="ba2-swf-text-block">
                <div class="ba2-swf-text-title">${escapeHtml(window._t('preview_swf_strings'))}</div>
                ${textRows ? `<ul class="ba2-swf-text-list">${textRows}</ul>` : `<div class="ba2-preview-empty">${escapeHtml(window._t('preview_swf_no_text'))}</div>`}
            </div>
            <div class="ba2-swf-text-block">
                <div class="ba2-swf-text-title">${escapeHtml(window._t('preview_swf_symbols'))}</div>
                ${symbolRows ? `<ul class="ba2-swf-text-list">${symbolRows}</ul>` : `<div class="ba2-preview-empty">${escapeHtml(window._t('preview_swf_no_symbols'))}</div>`}
            </div>
        `;
    } else {
        const zoom = manager.previewSwfImageZoom;
        const stageFrames = Array.isArray(swf.stageFrames) && swf.stageFrames.length
            ? swf.stageFrames
            : (swf.stageDataUrl ? [swf.stageDataUrl] : []);
        if (zoom === 'stage' && stageFrames[0]) {
            const fps = Math.max(1, Number(swf.fps) || 12);
            const hasPlayable = stageFrames.length > 1;
            const transport = hasPlayable
                ? renderMeshAnimTransport({ duration: stageFrames.length / fps })
                : '';
            content = `
                <button type="button" class="bundle-text-btn" id="btn-preview-swf-back">${escapeHtml(window._t('preview_material_back'))}</button>
                <div class="ba2-preview-stage ba2-swf-checker"><img id="ba2-swf-stage-img" alt="" src="${escapeAttr(stageFrames[0])}"></div>
                ${transport}
                <div class="ba2-preview-note">${escapeHtml(window._t('preview_swf_stage'))}</div>
            `;
        } else if (zoom != null && images[zoom]?.dataUrl) {
            const img = images[zoom];
            const label = [img.name, img.width && img.height ? `${img.width}×${img.height}` : '', img.format].filter(Boolean).join(' · ');
            content = `
                <button type="button" class="bundle-text-btn" id="btn-preview-swf-back">${escapeHtml(window._t('preview_material_back'))}</button>
                <div class="ba2-preview-stage ba2-swf-checker"><img alt="" src="${escapeAttr(img.dataUrl)}"></div>
                <div class="ba2-preview-note">${escapeHtml(label)}</div>
            `;
        } else {
            const stageRow = swf.stageDataUrl
                ? `<div class="ba2-material-row">
                    <button type="button" class="ba2-material-thumb ba2-swf-checker" data-swf-image="stage"><img alt="" src="${escapeAttr(swf.stageDataUrl)}"></button>
                    <div class="ba2-material-copy">
                        <div class="ba2-material-role">${escapeHtml(window._t('preview_swf_stage'))}</div>
                        <div class="ba2-material-path">${escapeHtml(`${swf.stageWidth || 0}×${swf.stageHeight || 0}`)}</div>
                    </div>
                </div>`
                : '';
            const rows = images.map((img, index) => {
                const thumb = img.dataUrl
                    ? `<button type="button" class="ba2-material-thumb ba2-swf-checker" data-swf-image="${index}"><img alt="" src="${escapeAttr(img.dataUrl)}"></button>`
                    : `<div class="ba2-material-thumb ba2-material-thumb--missing">${escapeHtml(window._t('preview_unavailable'))}</div>`;
                const size = img.width && img.height ? `${img.width}×${img.height}` : '';
                return `
                    <div class="ba2-material-row">
                        ${thumb}
                        <div class="ba2-material-copy">
                            <div class="ba2-material-role">${escapeHtml(img.name || window._t('preview_swf_bitmap', img.id ?? index))}</div>
                            <div class="ba2-material-path">${escapeHtml([size, img.format].filter(Boolean).join(' · '))}</div>
                        </div>
                    </div>
                `;
            }).join('');
            content = `
                <div class="ba2-material-list">
                    ${stageRow}${rows || (!swf.stageDataUrl ? `<div class="ba2-preview-empty">${escapeHtml(window._t('preview_swf_no_pictures'))}</div>` : '')}
                </div>
            `;
        }
    }

    return `
        ${previewHeader(manager, meta.join(' · '))}
        ${tabs}
        ${content}
    `;
}

function formatHexDump(base64) {
    let bin = '';
    try { bin = atob(base64 || ''); } catch (_) { return ''; }
    const lines = [];
    for (let i = 0; i < bin.length; i += 16) {
        const hex = [];
        let ascii = '';
        for (let j = 0; j < 16; j++) {
            if (i + j < bin.length) {
                const code = bin.charCodeAt(i + j);
                hex.push(code.toString(16).padStart(2, '0'));
                ascii += code >= 32 && code < 127 ? bin[i + j] : '.';
            } else {
                hex.push('  ');
            }
        }
        lines.push(`${i.toString(16).padStart(8, '0')}  ${hex.join(' ')}  ${ascii}`);
    }
    return lines.join('\n');
}

function textureReason(shape) {
    const status = shape.textureStatus || 'ok';
    if (status === 'ok') return '';
    const path = shape.texturePath || shape.material || '';
    if (status === 'material_not_found') return window._t('preview_tex_material_not_found', path);
    if (status === 'no_diffuse') return window._t('preview_tex_no_diffuse', path);
    if (status === 'texture_not_found') return window._t('preview_tex_not_found', path);
    if (status === 'decode_failed') return window._t('preview_tex_decode_failed', path, shape.textureFormat || '');
    return window._t('preview_tex_no_material');
}

function renderMeshPreview(manager, result) {
    const mesh = result.mesh || {};
    const allShapes = Array.isArray(mesh.shapes) ? mesh.shapes : [];
    const boneCount = mesh.bones && Array.isArray(mesh.bones.names) ? mesh.bones.names.length : 0;
    const anim = mesh.animation || null;
    const hasAnim = anim && Number(anim.frameCount) > 1 && Number(anim.duration) > 0;
    const isHkx = Boolean(anim) && boneCount > 0;
    const showModel = isHkx
        ? Boolean(manager._meshModelVisible) && allShapes.length > 0
        : allShapes.length > 0;
    const shapes = showModel ? allShapes : [];
    const skeleton = boneCount > 0 && shapes.length === 0;
    const materials = [...new Set(shapes.map(shape => shape.material).filter(Boolean))];
    const meta = skeleton
        ? (hasAnim
            ? window._t('preview_animation', boneCount, formatAudioDuration(anim.duration))
            : window._t('preview_skeleton', boneCount))
        : window._t('preview_mesh_stats', shapes.length, mesh.vertexCount || 0, mesh.triangleCount || 0);
    const skipped = mesh.skipped
        ? `<div class="ba2-preview-note">${escapeHtml(window._t('preview_shapes_skipped', mesh.skipped))}</div>`
        : '';
    const trimmed = hasAnim && anim.trimmed
        ? `<div class="ba2-preview-note">${escapeHtml(window._t('preview_hkx_trimmed'))}</div>`
        : '';
    const modelStatus = mesh.modelStatus || '';
    const modelNote = modelStatus === 'not_found'
        ? `<div class="ba2-preview-note">${escapeHtml(window._t('preview_hkx_model_not_found'))}</div>`
        : modelStatus === 'no_match'
            ? `<div class="ba2-preview-note">${escapeHtml(window._t('preview_hkx_model_no_match'))}</div>`
            : (showModel && mesh.modelPath
                ? `<div class="ba2-preview-note" title="${escapeAttr(mesh.modelPath)}">${escapeHtml(mesh.modelPath.split('/').pop())}</div>`
                : '');
    const materialNote = materials.length
        ? `<div class="ba2-preview-note" title="${escapeAttr(materials.join('\n'))}">${escapeHtml(materials[0])}${materials.length > 1 ? ` +${materials.length - 1}` : ''}</div>`
        : '';
    const reasons = shapes
        .map(shape => textureReason(shape))
        .filter(Boolean);
    const reasonHtml = reasons.length
        ? `<ul class="ba2-preview-reasons">${reasons.map(reason => `<li>${escapeHtml(reason)}</li>`).join('')}</ul>`
        : '';
    const wire = skeleton
        ? ''
        : `<button type="button" class="bundle-text-btn" id="btn-mesh-wire">${escapeHtml(window._t('preview_wireframe'))}</button>`;
    const modelLoading = Boolean(manager._meshModelLoading);
    const modelBtn = isHkx
        ? `<button type="button" class="bundle-text-btn${showModel ? ' ba2-preview-mesh-tool--on' : ''}" id="btn-mesh-model" ${modelLoading ? 'disabled' : ''}>${escapeHtml(
            modelLoading
                ? window._t('preview_hkx_model_loading')
                : (showModel ? window._t('preview_hkx_hide_model') : window._t('preview_hkx_show_model'))
        )}</button>`
        : '';
    const animStudioBtn = isHkx && isEditableAnimation(manager.previewPath)
        ? `<button type="button" class="bundle-text-btn" id="btn-mesh-anim-studio">${escapeHtml(window._t('anim_studio_preview_edit'))}</button>`
        : '';
    const transport = hasAnim ? renderMeshAnimTransport(anim) : '';
    return `
        ${previewHeader(manager, meta)}
        ${materialNote}
        ${modelNote}
        ${reasonHtml}
        ${skipped}
        ${trimmed}
        <div class="ba2-preview-stage ba2-preview-stage--mesh" id="ba2-mesh-stage"></div>
        ${transport}
        <div class="ba2-preview-mesh-tools">
            ${modelBtn}
            ${animStudioBtn}
            ${wire}
            <button type="button" class="bundle-text-btn" id="btn-mesh-reset">${escapeHtml(window._t('preview_reset_view'))}</button>
            <span class="ba2-preview-mesh-hint">${escapeHtml(window._t('preview_mesh_controls'))}</span>
        </div>
    `;
}

function renderMeshAnimTransport(anim) {
    const duration = Number(anim.duration) || 0;
    const totalLabel = formatAudioDuration(duration);
    const playLabel = window._t('preview_audio_play');
    return `
        <div class="ba2-mesh-anim" id="ba2-mesh-anim">
            <button type="button" class="ba2-audio-play" id="ba2-mesh-anim-play"
                title="${escapeAttr(window._t('preview_shortcut_space', playLabel))}" aria-label="${escapeAttr(playLabel)}">
                <span id="ba2-mesh-anim-icon-play" hidden><i data-lucide="play"></i></span>
                <span id="ba2-mesh-anim-icon-pause"><i data-lucide="pause"></i></span>
            </button>
            <input type="range" class="ba2-audio-slider ba2-mesh-anim-seek" id="ba2-mesh-anim-seek"
                min="0" max="1000" value="0" step="1" style="--value: 0%"
                aria-label="${escapeAttr(window._t('preview_audio_play'))}">
            <span class="ba2-audio-time" id="ba2-mesh-anim-time">0:00 / ${escapeHtml(totalLabel)}</span>
            <button type="button" class="ba2-audio-icon-btn ba2-audio-icon-btn--on" id="ba2-mesh-anim-loop"
                title="${escapeAttr(window._t('preview_audio_loop'))}" aria-label="${escapeAttr(window._t('preview_audio_loop'))}" aria-pressed="true">
                <i data-lucide="repeat"></i>
            </button>
        </div>
    `;
}

function getFilteredInspectorEntries(manager) {
    const filter = manager.inspectorFilter || '';
    let entries = manager.ba2Contents || [];
    if (filter) {
        entries = entries.filter(e => pathMatchesFilter(String(e.path || ''), filter));
    }
    return entries;
}

function findTreeNodeAtPath(root, folderPath) {
    if (!folderPath) return root;
    const parts = folderPath.split('/').filter(Boolean);
    let node = root;
    for (const part of parts) {
        if (!node.folders[part]) return null;
        node = node.folders[part];
    }
    return node;
}

function collectFolderPaths(manager, { foldersWithSubfoldersOnly = false } = {}) {
    const entries = getFilteredInspectorEntries(manager);
    if (!entries.length) return [];
    const tree = buildTreeFromEntries(entries);
    const out = [];
    const walk = (node, folderPath) => {
        for (const key of Object.keys(node.folders).sort((a, b) => a.localeCompare(b))) {
            const child = node.folders[key];
            const childPath = folderPath ? `${folderPath}/${key}` : key;
            const hasSubfolders = Object.keys(child.folders).length > 0;
            if (!foldersWithSubfoldersOnly || hasSubfolders) out.push(childPath);
            walk(child, childPath);
        }
    };
    walk(tree, '');
    return out;
}

function renderFolderChildrenHtml(manager, folderPath) {
    const entries = getFilteredInspectorEntries(manager);
    if (!entries.length) return '';
    const tree = buildTreeFromEntries(entries);
    const node = findTreeNodeAtPath(tree, folderPath);
    if (!node) return '';
    const depth = folderPath.split('/').filter(Boolean).length + 1;
    return renderTreeNode(node, folderPath, manager, depth, false);
}

function getBundleDisplayName(b) {
    return String(b?.name || b?.originalName || '')
        .replace(/^Bundles\//i, '')
        .replace(/\.ba2$/i, '');
}

function getPickerDisplayName(mod) {
    return String(mod?.name || mod?.originalName || '').replace(/^Disabled\//i, '').replace(/^Loose\//i, '');
}

function compareBundlesByName(a, b) {
    const opts = { sensitivity: 'base', numeric: true };
    const byName = getBundleDisplayName(a).localeCompare(getBundleDisplayName(b), undefined, opts);
    if (byName !== 0) return byName;
    return String(a?.originalName || '').localeCompare(String(b?.originalName || ''), undefined, opts);
}

function sortBundles(manager, bundles) {
    const list = [...bundles];
    if (manager.bundlesSortField === 'index') {
        const orderIndex = new Map();
        (Array.isArray(manager.bundlesCustomOrder) ? manager.bundlesCustomOrder : []).forEach((key, idx) => {
            const k = String(key || '');
            if (k && !orderIndex.has(k)) orderIndex.set(k, idx);
        });
        return list.sort((a, b) => {
            const ai = orderIndex.get(String(a?.originalName || '')) ?? Number.POSITIVE_INFINITY;
            const bi = orderIndex.get(String(b?.originalName || '')) ?? Number.POSITIVE_INFINITY;
            if (ai !== bi) return ai - bi;
            return compareBundlesByName(a, b);
        });
    }
    const dir = manager.bundlesSortOrder === 'desc' ? -1 : 1;
    return list.sort((a, b) => dir * compareBundlesByName(a, b));
}

export const BundleRenderer = {
    renderInspectorContent,
    renderInspectorToolbar,
    renderInspectorPathFooter,
    renderMeshPreview,
    renderSwfPreview,
    formatBa2Size,
    previewNoneMessage,
    renderExplorerTreeHtml,
    getInspectorCountLabel,
    renderFolderChildrenHtml,
    collectFolderPaths,
    renderPreviewPaneHtml,
    renderAudioDockHtml,

    render(manager, data) {
        if (manager.isAnimationStudio) {
            return manager.animationStudio.renderPage();
        }
        if (manager.isCreating) {
            return this.renderWizard(manager, data);
        }

        const bundles = this.getBundles(manager, data);

        if (bundles.length === 0) {
            return `
                <div class="bundle-page animate-fade" style="padding: 24px; display: flex; flex-direction: column; gap: 24px; height: 100%;">
                    <div class="mods-toolbar" style="background: var(--bg-surface); border: 1px solid var(--border-color); padding: 16px 24px; border-radius: 12px; display: flex; justify-content: space-between; align-items: center;">
                        <div class="toolbar-left" style="display: flex; align-items: center; gap: 16px;">
                            <div class="header-with-icon" style="display: flex; align-items: center; gap: 12px;">
                                <i data-lucide="archive" style="width: 24px; height: 24px; color: var(--primary-green);"></i>
                                <h2 style="margin: 0; font-size: 1.25rem; font-weight: 700;">${window._t('bundle_creations')}</h2>
                            </div>
                        </div>
                        <div class="tool-buttons">
                            <button type="button" class="btn-secondary" id="btn-open-anim-studio">
                                <i data-lucide="clapperboard"></i> ${escapeHtml(window._t('anim_studio_title'))}
                            </button>
                            <button class="btn-secondary" id="btn-show-wizard">
                                <i data-lucide="plus"></i> ${window._t('create_new_bundle')}
                            </button>
                        </div>
                    </div>

                    <div class="empty-state-container polished" style="flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: center; background: rgba(255, 255, 255, 0.02); border: 1px dashed rgba(255, 255, 255, 0.1); border-radius: 16px; text-align: center; padding: 48px;">
                        <div class="empty-state-icon" style="width: 80px; height: 80px; background: rgba(var(--primary-rgb), 0.12); border-radius: 50%; display: flex; align-items: center; justify-content: center; margin-bottom: 24px;">
                            <i data-lucide="layers" style="width: 40px; height: 40px; color: var(--primary-green);"></i>
                        </div>
                        <h3>${window._t('no_bundles_found')}</h3>
                        <p style="color: var(--text-muted); max-width: 400px; line-height: 1.6; margin-bottom: 32px;">${window._t('no_bundles_desc')}</p>
                        <button class="btn primary" id="btn-create-bundle" style="padding: 12px 24px; font-size: 1rem;">
                            <i data-lucide="plus"></i> ${window._t('create_first_bundle')}
                        </button>
                    </div>
                </div>`;
        }

        const searchPlaceholder = window._t('search_creations_placeholder') || window._t('search_mods_placeholder') || 'Search creations…';
        const lastSearch = String(manager.lastSearchTerm || '');

        return `
            <div class="bundle-page mods-page animate-fade" onclick="document.querySelectorAll('.bundle-menu-dropdown').forEach(e => e.remove())">
                <div class="mods-toolbar">
                    <div class="toolbar-left">
                        <div class="search-box">
                            <i data-lucide="search"></i>
                            <input type="text" id="bundles-search" placeholder="${escapeAttr(searchPlaceholder)}" value="${escapeAttr(lastSearch)}">
                            <button type="button" class="search-clear" id="bundles-search-clear" title="${escapeAttr(window._t('clear_search'))}" aria-label="${escapeAttr(window._t('clear_search'))}">
                                <i data-lucide="x"></i>
                            </button>
                        </div>
                    </div>
                    <div class="tool-buttons mods-toolbar-actions">
                        <button type="button" class="btn-secondary" id="btn-open-anim-studio">
                            <i data-lucide="clapperboard"></i>
                            <span>${escapeHtml(window._t('anim_studio_title'))}</span>
                        </button>
                        <button type="button" class="btn-secondary btn-deploy-primary" id="btn-show-wizard">
                            <i data-lucide="plus"></i>
                            <span>${window._t('create_new_bundle')}</span>
                        </button>
                    </div>
                </div>

                <div class="mods-list-container">
                    <div class="mods-table-container">
                        <table class="mods-table">
                            <colgroup>
                                <col class="col-drag-handle">
                                <col class="col-checkbox">
                                <col class="col-mod-name">
                                <col class="col-type">
                                <col class="col-version">
                                <col class="col-actions">
                            </colgroup>
                            <thead>
                                <tr>
                                    <th style="width: 44px"></th>
                                    <th style="width: 40px"></th>
                                    <th class="sortable" data-sort="name">${window._t('name')} ${this.renderBundlesSortIcon(manager, 'name')}</th>
                                    <th class="type-col-header">${window._t('type')}</th>
                                    <th class="version-col-header">${window._t('version')}</th>
                                    <th class="actions-col">${window._t('actions')}</th>
                                </tr>
                            </thead>
                            <tbody id="bundles-list-body">
                                ${bundles.map(b => this.renderBundleRow(b)).join('')}
                                <tr class="bundle-no-match-row" id="bundles-no-match" hidden>
                                    <td colspan="6" style="text-align: center; color: var(--text-muted); padding: 24px;">
                                        ${escapeHtml(window._t('bundles_no_matches') || 'No creations match your search.')}
                                    </td>
                                </tr>
                            </tbody>
                        </table>
                    </div>
                </div>
            </div>
        `;
    },

    /** The creations in the order the list shows them. */
    getBundles(manager, data) {
        return sortBundles(manager, (data?.mods ?? []).filter(m => m.isBundle));
    },

    renderBundleRow(b) {
        const isEnabled = b.status === 'enabled';
        const originalName = b.originalName || '';
        const displayName = getBundleDisplayName(b);
        const fileLabel = String(originalName || '').replace(/^Bundles\//i, '');
        const statusText = isEnabled ? window._t('in_mod_list') : window._t('storage_only');
        const displayVersion = (b.version && String(b.version).trim()) ? String(b.version).trim() : '-';
        const searchText = (displayName + ' ' + originalName + ' ' + fileLabel + ' ' + statusText + ' ' + displayVersion).toLowerCase();
        const safeOriginalNameAttr = escapeAttr(originalName);
        const safeStatusAttr = escapeAttr(b.status || '');
        const safeToggleArg = escapeJsSingleQuoted(originalName);
        const safeStatusArg = escapeJsSingleQuoted(b.status || 'disabled');
        return `
            <tr class="mod-row bundle-row ${isEnabled ? '' : 'mod-disabled'}" data-name="${safeOriginalNameAttr}" data-status="${safeStatusAttr}" data-search-text="${escapeAttr(searchText)}" draggable="false">
                <td class="drag-handle-cell">
                    <div class="drag-handle-wrapper" draggable="true" data-name="${safeOriginalNameAttr}">
                        <i data-lucide="grip-vertical"></i>
                    </div>
                </td>
                <td class="checkbox-cell" onclick="event.stopPropagation();">
                    <input type="checkbox" class="mod-select" ${isEnabled ? 'checked' : ''} onclick="window.handleToggleBundle('${safeToggleArg}', '${safeStatusArg}'); event.stopPropagation();">
                </td>
                <td class="mod-name-cell">
                    <div class="mod-name-wrapper">
                        <span class="mod-name" title="${escapeAttr(displayName)}">${escapeHtml(displayName)}</span>
                        <span class="mod-sep" style="display:none">/</span>
                        <span class="mod-filename" title="${escapeAttr(originalName)}" style="display:none">${escapeHtml(fileLabel)}</span>
                    </div>
                </td>
                <td class="type-cell">
                    <span class="badge badge-ba2">BA2</span>
                </td>
                <td class="version-cell" title="${escapeAttr(displayVersion)}">
                    <span class="mod-version-text">${escapeHtml(displayVersion)}</span>
                </td>
                <td class="actions-cell">
                    <div class="actions-cell-inner">
                        <span class="action-slot action-slot-update"></span>
                        <span class="action-slot action-slot-unverified">
                            <button type="button" class="btn-icon bundle-menu-trigger" title="${escapeAttr(window._t('actions'))}" data-name="${safeOriginalNameAttr}" data-status="${safeStatusAttr}" onclick="window.nuclearOpenBundleMenu(this); event.stopPropagation();" onpointerdown="event.stopPropagation();" onmousedown="event.stopPropagation();">
                                <i data-lucide="more-vertical"></i>
                            </button>
                        </span>
                        <span class="action-slot action-slot-edit">
                            <button type="button" class="btn-icon btn-edit-mod" title="${escapeAttr(window._t('edit_bundle') || 'Edit')}" data-name="${safeOriginalNameAttr}" onclick="window.handleEditBundle('${safeToggleArg}'); event.stopPropagation();" onpointerdown="event.stopPropagation();" onmousedown="event.stopPropagation();">
                                <i data-lucide="edit-3"></i>
                            </button>
                        </span>
                        <span class="action-slot action-slot-delete">
                            <button type="button" class="btn-icon btn-delete-mod" title="${escapeAttr(window._t('delete_file') || 'Delete')}" data-name="${safeOriginalNameAttr}" onclick="window.handleDeleteBundleWithConfirm && window.handleDeleteBundleWithConfirm('${safeToggleArg}'); event.stopPropagation();" onpointerdown="event.stopPropagation();" onmousedown="event.stopPropagation();" style="position: relative; z-index: 50; color: var(--danger-red);">
                                <i data-lucide="trash-2"></i>
                            </button>
                        </span>
                    </div>
                </td>
            </tr>
        `;
    },

    renderBundlesSortIcon(manager, field) {
        if (manager.bundlesSortField !== field) return '<i data-lucide="chevrons-up-down" class="sort-icon-muted"></i>';
        return manager.bundlesSortOrder === 'desc' ? '<i data-lucide="chevron-down" class="sort-icon-active"></i>' : '<i data-lucide="chevron-up" class="sort-icon-active"></i>';
    },

    renderWizard(manager, data) {
        const stagedInternal = Array.from(manager.selectedMods);
        const stagedExternal = Array.from(manager.externalFiles);
        const stagedFolders = Array.from(manager.selectedFolders || []);
        const totalStaged = stagedInternal.length + stagedExternal.length + stagedFolders.length;

        if (manager.isPickingInternal) {
            return this.renderInternalPicker(manager, data);
        }

        const formatLabel = window._t('bundle_format_auto');
        const editing = manager.editingBundle;
        const canCreate = manager.canCreateBundle();
        const canSelectArchive = manager.canUseArchiveSelection();
        const canExtract = manager.canExtractSelection();
        const createInfoLabel = escapeAttr(window._t('create_ba2_info_label'));
        const createInfoBody = escapeHtml(window._t('create_ba2_info'));

        return `
            <div class="bundle-wizard workspace-view">
                <div class="bundle-wizard-toolbar-wrap">
                    <div class="mods-toolbar bundle-wizard-toolbar bundle-wizard-toolbar-main">
                        <div class="toolbar-left bundle-wizard-nav">
                            <button class="btn-icon" id="btn-cancel-wizard" title="${window._t('back')}">
                                <i data-lucide="arrow-left"></i>
                            </button>
                            <div class="header-with-icon">
                                <h2 class="bundle-wizard-title">${editing ? escapeHtml(window._t('editing_bundle_title', editing.name)) : window._t('bundling_workspace')}</h2>
                            </div>
                        </div>
                        <div class="tool-buttons mods-toolbar-actions">
                            <button type="button" class="btn-secondary btn-deploy-primary btn-start-bundling" ${canCreate ? '' : 'disabled'}>
                                <i data-lucide="${editing ? 'save' : 'zap'}"></i>
                                <span>${window._t(editing ? 'save_bundle' : 'create_bundle')}</span>
                            </button>
                            <div class="bundle-create-info-wrap">
                                <button type="button" class="btn-secondary bundle-create-info-btn" id="btn-create-ba2-info" aria-expanded="false" aria-controls="create-ba2-info-popover" aria-describedby="create-ba2-info-popover" aria-label="${createInfoLabel}">
                                    <i data-lucide="info"></i>
                                </button>
                                <div class="bundle-create-info-popover" id="create-ba2-info-popover" role="tooltip" hidden>${createInfoBody}</div>
                            </div>
                            <div class="mods-actions-menu-wrap">
                                <button type="button" class="btn-secondary mods-actions-trigger" id="btn-bundle-actions" aria-haspopup="true" aria-expanded="false" title="${window._t('actions')}">
                                    <i data-lucide="more-horizontal"></i>
                                </button>
                                <div class="mods-actions-dropdown" id="bundle-actions-dropdown" hidden>
                                    <button type="button" class="mods-actions-item" id="btn-add-external">
                                        <i data-lucide="plus"></i>
                                        <span>${window._t('add_external_ba2')}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-add-internal">
                                        <i data-lucide="list-plus"></i>
                                        <span>${window._t('add_mod_from_list')}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-add-folder">
                                        <i data-lucide="folder-plus"></i>
                                        <span>${window._t('add_folder')}</span>
                                    </button>
                                    <div class="mods-actions-divider" role="separator"></div>
                                    <button type="button" class="mods-actions-item" id="btn-menu-select-all" ${canSelectArchive ? '' : 'disabled'}>
                                        <i data-lucide="list-checks"></i>
                                        <span>${window._t('inspector_select_all')}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-menu-deselect-all" ${canSelectArchive ? '' : 'disabled'}>
                                        <i data-lucide="list-minus"></i>
                                        <span>${window._t('inspector_deselect_all')}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-menu-isolate" ${canExtract ? '' : 'disabled'}>
                                        <i data-lucide="package-plus"></i>
                                        <span>${window._t('bundle_add_to_bundle')}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-menu-extract" ${canExtract ? '' : 'disabled'}>
                                        <i data-lucide="folder-open"></i>
                                        <span>${window._t('bundle_extract_to_folder')}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-menu-sounds" ${manager.hasSounds() ? '' : 'disabled'}>
                                        <i data-lucide="audio-lines"></i>
                                        <span>${window._t('sound_replacer_title')}</span>
                                    </button>
                                    <button type="button" class="mods-actions-item" id="btn-menu-anim-studio">
                                        <i data-lucide="clapperboard"></i>
                                        <span>${escapeHtml(window._t('anim_studio_title'))}</span>
                                    </button>
                                    <div class="mods-actions-divider" role="separator"></div>
                                    <button type="button" class="mods-actions-item danger" id="btn-clear-workspace">
                                        <i data-lucide="trash-2"></i>
                                        <span>${window._t('clear_workspace')}</span>
                                    </button>
                                </div>
                            </div>
                        </div>
                    </div>
                    <div class="bundle-create-panel">
                        <div class="bundle-create-grid">
                            <label class="bundle-field-group">
                                <span class="bundle-field-label">${window._t('bundle_format')}</span>
                                <select id="bundle-format-select" class="bundle-field">
                                    <option value="Auto" selected>${window._t('bundle_format_auto')}</option>
                                    <option value="General">${window._t('bundle_format_general')}</option>
                                    <option value="DDS">${window._t('bundle_format_dds')}</option>
                                </select>
                            </label>
                            <div class="bundle-field-group bundle-field-group--grow">
                                <span class="bundle-field-label">${window._t('output_name')}</span>
                                <div class="bundle-input-clear-wrap">
                                    <input type="text" id="bundle-name-input" placeholder="MyAmazingBundle" class="bundle-field" value="${escapeAttr(manager.bundleName)}" title="${escapeAttr(window._t(editing ? 'bundle_edit_name_locked' : 'created_in_bundles_dir'))}" ${editing ? 'disabled' : ''}>
                                    <button type="button" class="search-clear" id="bundle-name-clear" title="${escapeAttr(window._t('clear_text'))}" aria-label="${escapeAttr(window._t('clear_text'))}" ${manager.bundleName && !editing ? '' : 'hidden'}>
                                        <i data-lucide="x"></i>
                                    </button>
                                </div>
                            </div>
                            <label class="bundle-field-group">
                                <span class="bundle-field-label">${window._t('compression_level')}</span>
                                <select id="bundle-compression-select" class="bundle-field">
                                    ${['0', '1', '2', '3', '4', '5', '6', '7', '8', '9', 'Default'].map(level => `
                                    <option value="${level}" ${manager.bundleCompression === level ? 'selected' : ''}>${window._t(level === 'Default' ? 'compression_default' : `compression_level_${level}`)}</option>`).join('')}
                                </select>
                            </label>
                        </div>
                        <div class="bundle-create-summary">
                            <span>${window._t('total_items')}: <strong>${totalStaged}</strong></span>
                            <span class="bundle-summary-sep">·</span>
                            <span>${window._t('type')}: <strong id="bundle-type-summary">${formatLabel}</strong></span>
                        </div>
                    </div>
                </div>

                <div class="workspace-content">
                    <div class="bundle-file-entry-panel widget bundle-wizard-panel">
                        <div class="widget-header bundle-panel-header">
                            <h3>${window._t('file_entry')}</h3>
                            <div id="file-entry-header-toolbar" class="file-entry-header-toolbar">
                                ${(manager.inspectedBa2Path || manager.inspectedFolderPath) ? renderInspectorToolbar(manager) : ''}
                            </div>
                            <span class="bundle-workspace-count">${window._t('total_items')}: ${totalStaged}</span>
                        </div>
                        <div class="widget-content bundle-file-entry-body">
                            <div class="staged-list file-entry-drop" id="staged-drop-zone">
                                <div id="ba2-inspector-root">
                                    ${renderInspectorContent(manager)}
                                </div>
                            </div>
                            <div id="file-entry-path-footer" class="file-entry-path-footer">${renderInspectorPathFooter(manager)}</div>
                        </div>
                    </div>
                </div>
            </div>
        `;
    },

    renderInternalPicker(manager, data) {
        const byName = new Intl.Collator(undefined, { sensitivity: 'base', numeric: true });
        const mods = (data?.mods ?? [])
            .filter(m => m.type === 'ba2' && !m.isBundle)
            .map(mod => ({ mod, name: getPickerDisplayName(mod) }))
            .sort((a, b) => byName.compare(a.name, b.name));
        const clearLabel = escapeAttr(window._t('clear_search'));

        return `
            <div class="bundle-page mods-page mod-picker-page animate-fade">
                <div class="mods-toolbar">
                    <div class="toolbar-left">
                        <button type="button" class="btn-icon" id="btn-close-picker" title="${escapeAttr(window._t('finish_selecting'))}" aria-label="${escapeAttr(window._t('finish_selecting'))}">
                            <i data-lucide="arrow-left"></i>
                        </button>
                        <div class="search-box">
                            <i data-lucide="search"></i>
                            <input type="text" id="picker-search" placeholder="${escapeAttr(window._t('search_mods_placeholder'))}" value="${escapeAttr(manager.pickerSearchTerm)}">
                            <button type="button" class="search-clear" id="picker-search-clear" title="${clearLabel}" aria-label="${clearLabel}">
                                <i data-lucide="x"></i>
                            </button>
                        </div>
                        <h2 class="mod-picker-title">${escapeHtml(window._t('select_internal_mods'))}</h2>
                    </div>
                    <div class="tool-buttons mods-toolbar-actions">
                        <span class="mod-picker-count" id="picker-count-badge" aria-live="polite">${escapeHtml(window._t('n_selected_badge', manager.getStagedModCount()))}</span>
                        <button type="button" class="btn-secondary btn-deploy-primary" id="btn-picker-done">
                            <i data-lucide="check"></i>
                            <span>${escapeHtml(window._t('done'))}</span>
                        </button>
                    </div>
                </div>

                <div class="mods-list-container">
                    <div class="mods-table-container">
                        ${mods.length === 0 ? `
                            <div class="mod-picker-empty">
                                <i data-lucide="package-search"></i>
                                <h3>${escapeHtml(window._t('no_ba2_mods_found'))}</h3>
                                <p>${escapeHtml(window._t('ensure_internal_mods'))}</p>
                            </div>
                        ` : `
                            <table class="mods-table mod-picker-table">
                                <colgroup>
                                    <col class="col-checkbox">
                                    <col class="col-mod-name">
                                    <col class="col-type">
                                    <col class="col-version">
                                </colgroup>
                                <thead>
                                    <tr>
                                        <th></th>
                                        <th>${escapeHtml(window._t('name'))}</th>
                                        <th class="type-col-header">${escapeHtml(window._t('type'))}</th>
                                        <th class="version-col-header">${escapeHtml(window._t('version'))}</th>
                                    </tr>
                                </thead>
                                <tbody id="picker-list-body">
                                    ${mods.map(({ mod, name }) => this.renderPickerRow(manager, mod, name)).join('')}
                                    <tr id="picker-no-match" hidden>
                                        <td colspan="4" class="mod-picker-no-match">${escapeHtml(window._t('mods_no_matches'))}</td>
                                    </tr>
                                </tbody>
                            </table>
                        `}
                    </div>
                </div>
            </div>
        `;
    },

    renderPickerRow(manager, mod, name) {
        const originalName = mod.originalName || '';
        const files = Array.isArray(mod.files) ? mod.files.filter(Boolean) : [];
        const version = String(mod.version || '').trim() || '-';
        const type = mod.type || 'unknown';
        const isLoose = Boolean(mod.isLoose || type === 'loose');
        const fileCount = files.length === 1
            ? window._t('loose_mod_file_count_one')
            : window._t('loose_mod_file_count', files.length);
        const searchText = [name, originalName, ...files].join(' ').toLowerCase();
        return `
            <tr class="mod-row picker-row" data-name="${escapeAttr(originalName)}" data-search-text="${escapeAttr(searchText)}">
                <td class="checkbox-cell">
                    <input type="checkbox" class="mod-select" aria-label="${escapeAttr(name)}" ${manager.isModStaged(originalName) ? 'checked' : ''}>
                </td>
                <td class="mod-name-cell">
                    <div class="mod-name-wrapper">
                        <span class="mod-name" title="${escapeAttr(originalName)}">${escapeHtml(name)}</span>
                        ${isLoose ? `<span class="mod-loose-file-count">· ${escapeHtml(fileCount)}</span>` : ''}
                    </div>
                </td>
                <td class="type-cell">
                    <span class="badge badge-${escapeAttr(type)}">${escapeHtml(type.toUpperCase())}</span>
                </td>
                <td class="version-cell" title="${escapeAttr(version)}">
                    <span class="mod-version-text">${escapeHtml(version)}</span>
                </td>
            </tr>
        `;
    }
};
