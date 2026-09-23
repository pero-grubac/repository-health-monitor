import { describe, expect, it } from 'vitest';
import { KNOWN_LOGIN_ERRORS, loginErrorMessage } from './loginErrors';

describe('loginErrorMessage', () => {
	it('has a message for every code the API can send', () => {
		// Keep in step with GitHubLoginController.Errors (pinned by a test on the API side).
		expect([...KNOWN_LOGIN_ERRORS].sort()).toEqual(['denied', 'expired', 'failed', 'forbidden', 'unavailable']);
		for (const code of KNOWN_LOGIN_ERRORS) expect(loginErrorMessage(code)).toBeTruthy();
	});

	it('shows nothing when there is no error', () => {
		expect(loginErrorMessage(null)).toBeNull();
		expect(loginErrorMessage('')).toBeNull();
	});

	it('falls back to a generic message for an unknown code', () => {
		expect(loginErrorMessage('something-new')).toBe('Sign-in failed. Please try again.');
	});

	it('cannot be tricked into reading object prototype properties from the URL', () => {
		for (const hostile of ['constructor', '__proto__', 'toString', 'hasOwnProperty']) {
			expect(loginErrorMessage(hostile)).toBe('Sign-in failed. Please try again.');
		}
	});

	it('never echoes the code back, so a crafted link cannot inject text', () => {
		expect(loginErrorMessage('<script>alert(1)</script>')).not.toContain('script');
	});
});
