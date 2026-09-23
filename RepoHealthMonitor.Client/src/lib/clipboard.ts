/**
 * Copies text to the clipboard. Returns whether it worked, so the caller can say so or fall back to
 * showing the text for manual copying. The modern API only exists in secure contexts (https or localhost),
 * so an older fallback is tried when it is missing or refuses.
 */
export async function copyText(text: string): Promise<boolean> {
	try {
		if (navigator.clipboard?.writeText) {
			await navigator.clipboard.writeText(text);
			return true;
		}
	} catch {
		// Blocked or unavailable: fall through to the fallback.
	}

	try {
		const area = document.createElement('textarea');
		area.value = text;
		area.setAttribute('readonly', '');
		area.style.position = 'fixed';
		area.style.opacity = '0';
		document.body.appendChild(area);
		area.select();
		const ok = document.execCommand('copy');
		area.remove();
		return ok;
	} catch {
		return false;
	}
}
