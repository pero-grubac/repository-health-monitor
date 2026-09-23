/**
 * Messages for the failure codes the API puts in /admin/login?error=...
 * The codes are defined by GitHubLoginController.Errors; a test on the API side pins their names.
 */
const MESSAGES: Record<string, string> = {
	denied: 'Sign-in was cancelled.',
	expired: 'That sign-in attempt expired, or was not started in this browser. Please try again.',
	failed: 'GitHub could not confirm your sign-in. Please try again.',
	forbidden: 'This GitHub account is not allowed to manage RepoHealth.',
	unavailable: 'Sign-in is not set up on this server yet.'
};

/** A message for a code, a generic one for a code we do not know, and nothing at all when there is no error. */
export function loginErrorMessage(code: string | null): string | null {
	if (!code) return null;
	return Object.hasOwn(MESSAGES, code) ? MESSAGES[code] : 'Sign-in failed. Please try again.';
}

export const KNOWN_LOGIN_ERRORS = Object.keys(MESSAGES);
