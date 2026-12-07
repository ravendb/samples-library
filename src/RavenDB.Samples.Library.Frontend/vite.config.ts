import { defineConfig, loadEnv } from 'vite';
import { sveltekit } from '@sveltejs/kit/vite';
import adapter from '@sveltejs/adapter-auto';
import { vitePreprocess } from '@sveltejs/vite-plugin-svelte';
import { playwright } from '@vitest/browser-playwright';

export default defineConfig(({ mode }) => {
	// load env, including VITE_PORT passed by Aspire
	const env = loadEnv(mode, process.cwd(), '');

	return {
		// SvelteKit 3 no longer reads svelte.config.js — config lives on the plugin.
		plugins: [
			sveltekit({
				preprocess: vitePreprocess(),
				adapter: adapter(),
				// SvelteKit 3 renamed $lib to #lib; keep the $lib alias to avoid churn.
				alias: {
					$lib: 'src/lib'
				}
			})
		],
		// VITE_PORT is injected by Aspire for `dev`; it is absent during test runs,
		// so only set the port when it parses to a real number (NaN breaks the server).
		server: env.VITE_PORT ? { port: parseInt(env.VITE_PORT) } : {},
		define: {
			// Expose APP_HTTP as BASE_API_HTTP for client-side access
			_BASE_API_HTTP_: JSON.stringify(process.env.APP_HTTP ?? '')
		},
		test: {
			expect: { requireAssertions: true },
			projects: [
				{
					// Vitest 5 inline projects inherit the root config (plugins, aliases) by default.
					extends: true,
					test: {
						name: 'client',
						browser: {
							enabled: true,
							provider: playwright(),
							headless: true,
							instances: [{ browser: 'chromium' }]
						},
						include: ['src/**/*.svelte.{test,spec}.{js,ts}'],
						exclude: ['src/lib/server/**'],
						setupFiles: ['./vitest-setup-client.ts']
					}
				},
				{
					extends: true,
					test: {
						name: 'server',
						environment: 'node',
						include: ['src/**/*.{test,spec}.{js,ts}'],
						exclude: ['src/**/*.svelte.{test,spec}.{js,ts}']
					}
				}
			]
		}
	};
});
