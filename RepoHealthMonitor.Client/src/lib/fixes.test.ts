import { describe, expect, it } from 'vitest';
import type { FixPreview } from '#lib/api/types.ts';
import { ACTION_LABEL, MAX_FILE, MAX_PR_BODY, MAX_PR_TITLE, committableFiles, copyOnlyFiles, editProblem, fileBoxLabel, initialEdit, isEdited, toRequest } from './fixes';

const preview = (extra: Partial<FixPreview> = {}): FixPreview => ({
	available: true,
	reason: null,
	summary: 'A .gitignore.',
	files: [{ path: '.gitignore', action: 'Create', content: 'node_modules/\n', explanation: 'x', canCommit: true }],
	suggestedDescription: null,
	pullRequest: { title: 'Fix: No .gitignore', body: 'Body', branch: 'repohealth/fix-gitignore' },
	canOpenPullRequest: true,
	pullRequestNumber: null,
	pullRequestUrl: null,
	...extra
});

describe('initialEdit', () => {
	it('starts with exactly what the app suggests', () => {
		expect(initialEdit(preview())).toEqual({
			title: 'Fix: No .gitignore',
			body: 'Body',
			files: [{ path: '.gitignore', action: 'Create', content: 'node_modules/\n' }]
		});
	});

	it('leaves out the files that can only be copied, so they can never be sent to the API', () => {
		const workflow = { path: '.github/workflows/ci.yml', action: 'Create' as const, content: 'on: push', explanation: 'x', canCommit: false };
		const p = preview({ files: [...preview().files, workflow] });

		expect(initialEdit(p).files.map((f) => f.path)).toEqual(['.gitignore']);
		expect(committableFiles(p).map((f) => f.path)).toEqual(['.gitignore']);
		expect(copyOnlyFiles(p).map((f) => f.path)).toEqual(['.github/workflows/ci.yml']);
	});

	it('is empty when there is nothing to open', () => {
		expect(initialEdit(preview({ files: [], pullRequest: null }))).toEqual({ title: '', body: '', files: [] });
	});
});

describe('isEdited', () => {
	const original = initialEdit(preview());

	it('is false for the same text and true for a changed title, description or file', () => {
		expect(isEdited(structuredClone(original), original)).toBe(false);
		expect(isEdited({ ...original, title: 'Other' }, original)).toBe(true);
		expect(isEdited({ ...original, body: 'Other' }, original)).toBe(true);
		expect(isEdited({ ...original, files: [{ ...original.files[0], content: 'changed' }] }, original)).toBe(true);
	});

	it('notices a dropped file', () => {
		expect(isEdited({ ...original, files: [] }, original)).toBe(true);
	});
});

describe('editProblem', () => {
	const ok = initialEdit(preview());

	it('accepts the suggestion as it is', () => {
		expect(editProblem(ok)).toBeNull();
	});

	it('needs a title, within the limit', () => {
		expect(editProblem({ ...ok, title: '  ' })).toBe('Give the pull request a title.');
		expect(editProblem({ ...ok, title: 't'.repeat(MAX_PR_TITLE) })).toBeNull();
		expect(editProblem({ ...ok, title: 't'.repeat(MAX_PR_TITLE + 1) })).toBe('The title can be at most 256 characters (it is 257).');
	});

	it('limits the description, but allows it to be empty', () => {
		expect(editProblem({ ...ok, body: '' })).toBeNull();
		expect(editProblem({ ...ok, body: 'b'.repeat(MAX_PR_BODY + 1) })).toContain('The description can be at most');
	});

	it('refuses an empty file and one over the limit, naming it', () => {
		expect(editProblem({ ...ok, files: [{ ...ok.files[0], content: '  \n ' }] })).toBe('.gitignore is empty. Put something in it, or close this panel.');
		expect(editProblem({ ...ok, files: [{ ...ok.files[0], content: 'x'.repeat(MAX_FILE + 1) }] })).toContain('.gitignore is longer than');
	});

	it('refuses a pull request with no files', () => {
		expect(editProblem({ ...ok, files: [] })).toBe('There is nothing to put in the pull request.');
	});
});

describe('toRequest', () => {
	it('sends the trimmed title, the body as written, and each file with the action it was shown with', () => {
		const request = toRequest({ title: '  Fix it  ', body: 'B', files: [{ path: 'README.md', action: 'Append', content: '## Usage\n' }] });

		expect(request).toEqual({ title: 'Fix it', body: 'B', files: [{ path: 'README.md', action: 'Append', content: '## Usage\n' }] });
	});

	it('does not share the file objects with the editor, so later typing cannot change a request in flight', () => {
		const edit = initialEdit(preview());
		const request = toRequest(edit);

		edit.files[0].content = 'typed afterwards';

		expect(request.files[0].content).toBe('node_modules/\n');
	});
});

describe('labels', () => {
	it('say whether a file is new or added to', () => {
		expect(ACTION_LABEL.Create).toBe('New file');
		expect(ACTION_LABEL.Append).toBe('Added to the end of the file');
		expect(fileBoxLabel('Create')).toBe('The file');
		expect(fileBoxLabel('Append')).toBe('The text to add');
	});
});
