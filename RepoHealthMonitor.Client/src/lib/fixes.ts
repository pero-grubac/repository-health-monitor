import type { FixAction, FixFile, FixPreview } from '#lib/api/types.ts';
import type { OpenPullRequestRequest } from '#lib/api/admin.ts';

/** The API enforces the same limits. */
export const MAX_PR_TITLE = 256;
export const MAX_PR_BODY = 65536;
export const MAX_FILE = 200_000;

export interface FixEdit {
	title: string;
	body: string;
	files: { path: string; action: FixAction; content: string }[];
}

/** The files that go in the pull request. The API refuses the others (anything under .github/), and so does this. */
export const committableFiles = (preview: FixPreview): FixFile[] => preview.files.filter((f) => f.canCommit);

/** The files that are only shown, to be copied by hand. */
export const copyOnlyFiles = (preview: FixPreview): FixFile[] => preview.files.filter((f) => !f.canCommit);

/** What the boxes hold when the panel opens: exactly what the app suggests. */
export function initialEdit(preview: FixPreview): FixEdit {
	return {
		title: preview.pullRequest?.title ?? '',
		body: preview.pullRequest?.body ?? '',
		files: committableFiles(preview).map((f) => ({ path: f.path, action: f.action, content: f.content }))
	};
}

/** Whether anything differs from what was suggested. */
export function isEdited(edit: FixEdit, original: FixEdit): boolean {
	return (
		edit.title !== original.title ||
		edit.body !== original.body ||
		edit.files.length !== original.files.length ||
		edit.files.some((f, i) => f.content !== original.files[i]?.content)
	);
}

/** What is wrong with the text, in a sentence, or null when a pull request can be opened from it. */
export function editProblem(edit: FixEdit): string | null {
	if (edit.title.trim() === '') return 'Give the pull request a title.';
	if (edit.title.length > MAX_PR_TITLE) return `The title can be at most ${MAX_PR_TITLE} characters (it is ${edit.title.length}).`;
	if (edit.body.length > MAX_PR_BODY) return `The description can be at most ${MAX_PR_BODY} characters (it is ${edit.body.length}).`;
	if (edit.files.length === 0) return 'There is nothing to put in the pull request.';

	for (const file of edit.files) {
		if (file.content.trim() === '') return `${file.path} is empty. Put something in it, or close this panel.`;
		if (file.content.length > MAX_FILE) return `${file.path} is longer than ${MAX_FILE.toLocaleString('en')} characters.`;
	}
	return null;
}

/** The request as the API takes it: the text in the boxes, and what each file was when it was shown. */
export function toRequest(edit: FixEdit): OpenPullRequestRequest {
	return { title: edit.title.trim(), body: edit.body, files: edit.files.map((f) => ({ ...f })) };
}

export const ACTION_LABEL: Record<FixAction, string> = {
	Create: 'New file',
	Append: 'Added to the end of the file'
};

/** The heading over a file's text box. */
export const fileBoxLabel = (action: FixAction) => (action === 'Create' ? 'The file' : 'The text to add');
