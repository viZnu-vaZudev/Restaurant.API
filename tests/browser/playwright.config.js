import { defineConfig } from '@playwright/test';

export default defineConfig({
  workers: 1,
  use: {
    baseURL: process.env.FOUNDATION_BROWSER_ORIGIN ?? 'https://localhost:7044',
    viewport: { width: 390, height: 844 },
    launchOptions: { chromiumSandbox: true },
  },
});
