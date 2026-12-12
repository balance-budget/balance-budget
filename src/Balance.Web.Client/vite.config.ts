/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react-swc';
import tailwindcss from '@tailwindcss/vite';
import { tanstackRouter } from '@tanstack/router-plugin/vite';
import { lingui } from '@lingui/vite-plugin';
import { linguiMacroSwcPlugin } from '@lingui/swc-plugin/options';
import { openApiCodegen } from './vite-plugin-openapi-codegen.ts';

export default defineConfig({
    plugins: [
        openApiCodegen(),
        tanstackRouter({ target: 'react', autoCodeSplitting: true }),
        // plugin-react v6 transforms via oxc and has no Babel hook, so the Lingui
        // macros (<Trans>, t``) are compiled by the SWC plugin here; @lingui/vite-plugin
        // compiles `.po` catalogs to message objects on import (ADR-0022).
        // The Wasm plugin's AST layout must match the @swc/core host runtime, which is
        // why @swc/core is a direct devDependency instead of a transitive one: it pins
        // the host new enough for the swc_core version @lingui/swc-plugin was built with.
        react({ plugins: [linguiMacroSwcPlugin()] }),
        lingui(),
        tailwindcss(),
    ],
    build: {
        // Build straight into the ASP.NET host's web root so the standard
        // static-web-assets discovery pipeline picks the SPA up on publish
        // and MapStaticAssets() serves it. See ADR-0023.
        outDir: '../Balance.Web/wwwroot',
        emptyOutDir: true,
        sourcemap: true,
        rolldownOptions: {
            output: {
                codeSplitting: {
                    // Keep every es-toolkit module in a single chunk. Rolldown
                    // mis-links its lazily-initialized CommonJS factories when
                    // they are shared across split chunks (recharts core vs the
                    // Sankey in the reports chunk), emitting a self-referential
                    // `var n = n()` that throws "n is not a function" at runtime.
                    // See https://github.com/rolldown/rolldown — reproduced with
                    // rolldown 1.0.3 and 1.1.0; grouping avoids the cross-chunk
                    // factory references entirely.
                    groups: [{ name: 'es-toolkit', test: /node_modules\/es-toolkit\// }],
                },
            },
        },
    },
    server: {
        proxy: {
            '/api': {
                target: 'http://localhost:5248',
                changeOrigin: true,
                xfwd: true,
                secure: false,
            },
        },
    },
    test: {
        include: ['src/**/*.test.ts', 'src/**/*.test.tsx'],
        environment: 'node',
        setupFiles: ['src/test.setup.ts'],
    },
});
