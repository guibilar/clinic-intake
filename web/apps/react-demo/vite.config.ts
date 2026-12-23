import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

export default defineConfig({
  // The web server has the main client at "/" and this one below it.
  base: '/react/',
  plugins: [react()],
  // The security policy of the web server allows no script and no font inside a page.
  build: { assetsInlineLimit: 0, modulePreload: { polyfill: false } },
  server: { port: 4300, proxy: { '/api': 'http://localhost:5080' } },
  test: { environment: 'jsdom', globals: true },
});
