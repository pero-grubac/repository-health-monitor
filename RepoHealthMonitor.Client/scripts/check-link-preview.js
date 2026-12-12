// Runs after `vite build` and fails the build when the link preview would break: a tag missing, a URL that is relative or
// points at another site, or an image that is not published at the size the tags state. It also makes sure the strict
// Content-Security-Policy is still in the page, since the tags sit next to it in app.html.
//
// Usage: node scripts/check-link-preview.js [build directory, default "build"]

import { existsSync, readFileSync, statSync } from 'node:fs';
import { join, resolve } from 'node:path';

const SITE = 'https://repository-health-monitor.vercel.app';
const IMAGE_WIDTH = 1200;
const IMAGE_HEIGHT = 630;
const IMAGE_MAX_BYTES = 300 * 1024;

const REQUIRED = [
	'og:type',
	'og:site_name',
	'og:url',
	'og:title',
	'og:description',
	'og:image',
	'og:image:type',
	'og:image:width',
	'og:image:height',
	'og:image:alt',
	'twitter:card',
	'twitter:title',
	'twitter:description',
	'twitter:image',
	'twitter:image:alt'
];
const URL_TAGS = ['og:url', 'og:image', 'twitter:image'];

const buildDir = resolve(process.argv[2] ?? 'build');
const errors = [];

/** @param {string} tag */
function attributes(tag) {
	/** @type {Record<string, string>} */
	const attrs = {};
	for (const m of tag.matchAll(/([a-zA-Z][\w:-]*)\s*=\s*"([^"]*)"/g)) attrs[m[1].toLowerCase()] = m[2];
	return attrs;
}

/** @param {string} label @param {string | undefined} value */
function checkAbsolute(label, value) {
	if (!value) return null;
	let url;
	try {
		url = new URL(value);
	} catch {
		errors.push(`${label} is not an absolute URL: "${value}"`);
		return null;
	}
	if (url.origin !== SITE) errors.push(`${label} must be on ${SITE}, it is "${value}"`);
	return url;
}

const indexPath = join(buildDir, 'index.html');
if (!existsSync(indexPath)) {
	console.error(`check-link-preview: ${indexPath} does not exist. Run vite build first.`);
	process.exit(1);
}
const html = readFileSync(indexPath, 'utf8');
const head = html.slice(0, html.indexOf('</head>') === -1 ? html.length : html.indexOf('</head>'));

/** @type {Map<string, string[]>} */
const meta = new Map();
let csp = '';
for (const [tag] of head.matchAll(/<meta\b[^>]*>/gi)) {
	const a = attributes(tag);
	const key = a.property ?? a.name;
	if (key && a.content !== undefined) meta.set(key, [...(meta.get(key) ?? []), a.content]);
	if (a['http-equiv']?.toLowerCase() === 'content-security-policy') csp = a.content ?? '';
}
const canonicals = [...head.matchAll(/<link\b[^>]*>/gi)]
	.map(([tag]) => attributes(tag))
	.filter((a) => a.rel?.toLowerCase() === 'canonical')
	.map((a) => a.href);

/** @param {string} key */
const one = (key) => meta.get(key)?.[0];

for (const key of REQUIRED) {
	const values = meta.get(key) ?? [];
	if (values.length === 0 || !values[0].trim()) errors.push(`missing <meta> ${key}`);
	if (values.length > 1) errors.push(`<meta> ${key} appears ${values.length} times`);
}
if (canonicals.length !== 1) errors.push(`expected one <link rel="canonical">, found ${canonicals.length}`);

for (const key of URL_TAGS) checkAbsolute(key, one(key));
checkAbsolute('canonical link', canonicals[0]);

if (one('og:url') && canonicals[0] && one('og:url') !== canonicals[0])
	errors.push(`og:url (${one('og:url')}) and the canonical link (${canonicals[0]}) differ`);
if (one('og:image') !== one('twitter:image')) errors.push('og:image and twitter:image differ');
if (one('twitter:card') && one('twitter:card') !== 'summary_large_image')
	errors.push(`twitter:card should be summary_large_image for a ${IMAGE_WIDTH}x${IMAGE_HEIGHT} image`);
if (one('og:image:type') && one('og:image:type') !== 'image/png') errors.push('og:image:type must be image/png');

const statedWidth = Number(one('og:image:width'));
const statedHeight = Number(one('og:image:height'));
if (statedWidth !== IMAGE_WIDTH || statedHeight !== IMAGE_HEIGHT)
	errors.push(`og:image:width/height state ${one('og:image:width')}x${one('og:image:height')}, expected ${IMAGE_WIDTH}x${IMAGE_HEIGHT}`);

// The image must be in the build output, which is exactly what gets published, at the size the tags state.
const imageUrl = (() => {
	try {
		return new URL(one('og:image') ?? '');
	} catch {
		return null;
	}
})();
if (imageUrl && imageUrl.origin === SITE) {
	const file = join(buildDir, decodeURIComponent(imageUrl.pathname));
	if (!existsSync(file)) {
		errors.push(`og:image ${imageUrl.pathname} is not in the build output (${file})`);
	} else {
		const bytes = readFileSync(file);
		const size = statSync(file).size;
		const isPng = bytes.subarray(0, 8).equals(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]));
		if (!isPng || bytes.toString('latin1', 12, 16) !== 'IHDR') {
			errors.push(`${imageUrl.pathname} is not a PNG file`);
		} else {
			const width = bytes.readUInt32BE(16);
			const height = bytes.readUInt32BE(20);
			if (width !== statedWidth || height !== statedHeight)
				errors.push(`${imageUrl.pathname} is ${width}x${height}, the tags state ${statedWidth}x${statedHeight}`);
		}
		if (size >= IMAGE_MAX_BYTES)
			errors.push(`${imageUrl.pathname} is ${(size / 1024).toFixed(1)} KB, it must stay under ${IMAGE_MAX_BYTES / 1024} KB`);
	}
}

// The strict policy SvelteKit writes into the page must still be there and still be strict.
if (!csp) {
	errors.push('the Content-Security-Policy <meta> tag is missing from index.html');
} else {
	if (!/default-src 'none'/.test(csp)) errors.push("the Content-Security-Policy lost default-src 'none'");
	const scriptSrc = csp.match(/script-src([^;]*)/)?.[1] ?? '';
	if (/'unsafe-inline'|'unsafe-eval'|\*/.test(scriptSrc)) errors.push(`script-src is no longer strict: "${scriptSrc.trim()}"`);
}

if (errors.length > 0) {
	console.error(`check-link-preview: ${errors.length} problem(s) in ${indexPath}`);
	for (const e of errors) console.error(`  - ${e}`);
	process.exit(1);
}
console.log(`check-link-preview: tags are absolute on ${SITE}, ${imageUrl?.pathname} is ${IMAGE_WIDTH}x${IMAGE_HEIGHT}, CSP is in place`);
