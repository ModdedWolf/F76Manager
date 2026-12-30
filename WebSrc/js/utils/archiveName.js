const PLAIN_TEXT = /^[\x20-\x7E]*$/;

export function isArchiveDisplayName(displayName, fileKey) {
    const shown = String(displayName || '').trim();
    return shown !== '' && /\.ba2$/i.test(String(fileKey || '')) && !PLAIN_TEXT.test(shown);
}
