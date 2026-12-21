const PLAIN_TEXT = /^[\x20-\x7E]*$/;

/**
 * True when an archive's listed name is one the game cannot load, so the file is stored under a plain
 * file name and the name in the list is the one to show and edit.
 */
export function isArchiveDisplayName(displayName, fileKey) {
    const shown = String(displayName || '').trim();
    return shown !== '' && /\.ba2$/i.test(String(fileKey || '')) && !PLAIN_TEXT.test(shown);
}
