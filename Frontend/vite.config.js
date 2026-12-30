import { defineConfig, loadEnv } from 'vite';
import react from '@vitejs/plugin-react';
import basicSsl from '@vitejs/plugin-basic-ssl';
import { readFileSync } from 'fs';
import { fileURLToPath } from 'url';

// App version (from package.json) — shown on the login page and the top bar next to the environment label.
const APP_VERSION = JSON.parse(readFileSync('./package.json', 'utf-8')).version;
// Build stamp: shown on the login footer and written to dist/version.json so a stale
// (cached) index.html can be detected and reloaded by the browser.
const BUILD_STAMP = new Date().toISOString().replace(/\.\d+Z$/, 'Z');
const versionFile = () => ({
    name: 'nfa-version-file',
    apply: 'build',
    generateBundle() {
        this.emitFile({ type: 'asset', fileName: 'version.json', source: JSON.stringify({ build: BUILD_STAMP }) });
    },
});

// https://vite.dev/config/
export default defineConfig(({ mode }) => {
    const env = loadEnv(mode, process.cwd(), '');
    const mobileApp = env.VITE_APP_TARGET === 'android';   // npm run build:app
    return {
        plugins: [react(), versionFile(), basicSsl()],
        // The Android app contains its three pages only.
        resolve: { alias: mobileApp ? [{ find: /^\.\/routes\/AppRoutes$/, replacement: fileURLToPath(new URL('./src/routes/MobileRoutes.jsx', import.meta.url)) }] : [] },
        define: { __APP_BUILD__: JSON.stringify(BUILD_STAMP), __APP_VERSION__: JSON.stringify(APP_VERSION) },
        // Base path: '/' for site root, or e.g. '/nfa/' when hosted as an IIS virtual application.
        base: env.VITE_BASE_PATH || '/',
        server: {
            port: Number(env.VITE_DEV_PORT || 5173),
            strictPort: true,
            open: false,
            // Serve the dev site over HTTPS so the API's Secure/SameSite auth cookie is accepted
            // (matches the HTTPS backend). basicSsl() provides a self-signed localhost certificate.
            https: true,
            // Forwards /api calls to the ASP.NET Core backend during development (used once API mode is enabled).
            // secure:false lets the proxy accept the backend's self-signed dev certificate.
            proxy: {
                '/api': { target: env.VITE_API_PROXY_TARGET || 'https://localhost:7180', changeOrigin: true, secure: false },
                '/swagger': { target: env.VITE_API_PROXY_TARGET || 'https://localhost:7180', changeOrigin: true, secure: false },
            },
        },
        preview: { port: 4173 },
        build: {
            outDir: 'dist',
            sourcemap: mode !== 'production' && !mobileApp,
            chunkSizeWarningLimit: 900,
            rollupOptions: {
                output: {
                    manualChunks: {
                        react: ['react', 'react-dom', 'react-router-dom'],
                        msal: ['@azure/msal-browser'],
                    },
                },
            },
        },
        test: { environment: 'node', include: ['src/__tests__/**/*.test.js'] },
    };
});