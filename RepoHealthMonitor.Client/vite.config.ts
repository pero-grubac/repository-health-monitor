import adapter from '@sveltejs/adapter-static';
import { sveltekit } from '@sveltejs/kit/vite';
import tailwindcss from '@tailwindcss/vite';
import { defineConfig } from 'vitest/config';

export default defineConfig({
	plugins: [
		tailwindcss(),
		sveltekit({
			compilerOptions: {
				// Force runes mode for the project, except for libraries. Can be removed in svelte 6.
				runes: ({ filename }) =>
					filename.split(/[/\\]/).includes('node_modules') ? undefined : true
			},

			// Static SPA: every route falls back to index.html and is rendered in the browser.
			adapter: adapter({ fallback: 'index.html' }),

			// The page may run only its own scripts (SvelteKit adds a hash for its one inline start-up script), load only its own
			// images, fonts and styles, and talk only to its own origin, which is where the API is reached. So even if a script got
			// into a page, it could not load more code or send anything to another site. frame-ancestors cannot go in a meta tag;
			// it is in vercel.json with the other headers.
			csp: {
				mode: 'hash',
				directives: {
					'default-src': ['none'],
					'script-src': ['self'],
					'style-src': ['self', 'unsafe-inline'],
					'img-src': ['self', 'data:'],
					'font-src': ['self'],
					'connect-src': ['self'],
					'manifest-src': ['self'],
					'base-uri': ['none'],
					'object-src': ['none'],
					'form-action': ['self']
				}
			}
		})
	],
	test: {
		include: ['src/**/*.test.ts'],
		environment: 'node'
	},
	server: {
		port: 5173,
		// Same-origin in dev too, mirrors the Vercel rewrite of /api/* in production.
		proxy: { '/api': 'http://localhost:5000' }
	},
	// `npm run preview` serves the production build, and needs the same forwarding as the dev server.
	preview: {
		proxy: { '/api': 'http://localhost:5000' }
	}
});
