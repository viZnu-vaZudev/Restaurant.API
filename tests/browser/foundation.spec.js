import { createHmac } from 'node:crypto';
import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

const portalFixture = 'portal@foundation.example.test';
const adminFixture = 'admin@foundation.example.test';

async function checkAccessibility(page) {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
    .analyze();
  expect(results.violations).toEqual([]);
}

async function submitPassword(page, email) {
  await page.getByRole('link', { name: 'Sign in', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill(process.env.FOUNDATION_BROWSER_PASSWORD);
  await page.getByRole('button', { name: 'Continue' }).click();
}

function authenticatorCode(key) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  const encoded = [...key].map((character) => alphabet.indexOf(character).toString(2).padStart(5, '0')).join('');
  const bytes = Buffer.from(encoded.match(/.{8}/g).map((byte) => Number.parseInt(byte, 2)));
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30_000)));
  const digest = createHmac('sha1', bytes).update(counter).digest();
  const offset = digest.at(-1) & 15;
  return String((digest.readUInt32BE(offset) & 0x7fffffff) % 1_000_000).padStart(6, '0');
}

test('Customer loads an accessible anonymous PWA and reaches the API', async ({ page }, info) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Restaurant dining' })).toBeVisible();
  await expect(page.getByRole('status')).toHaveText('Connected');
  await expect(page.locator('link[rel="manifest"]')).toHaveCount(1);
  await expect.poll(() => page.evaluate(async () => {
    const registration = await navigator.serviceWorker.getRegistration();
    return registration?.active?.state;
  })).toBe('activated');
  await checkAccessibility(page);
  await page.screenshot({ path: info.outputPath('customer.png') });
});

test('Portal protects the session, permits scoped staff, and signs out', async ({ page, context }, info) => {
  await page.goto('/portal/');
  await expect(page.getByRole('heading', { name: 'Menu Management' })).toBeVisible();
  await checkAccessibility(page);
  await submitPassword(page, portalFixture);
  await expect(page.getByRole('status')).toHaveText('Signed in as Foundation staff');

  const cookies = await context.cookies();
  const browserSession = cookies.find(({ name }) => name === '__Host-restaurant-session');
  const issuerSession = cookies.find(({ name }) => name === '__Host-restaurant-identity');
  expect(browserSession).toMatchObject({ httpOnly: true, secure: true, path: '/' });
  expect(issuerSession).toMatchObject({ httpOnly: true, secure: true, path: '/' });
  expect(await page.evaluate(() => Object.keys(localStorage))).toEqual([]);
  await checkAccessibility(page);
  await page.screenshot({ path: info.outputPath('portal.png') });

  await page.goto('/global-admin/');
  await expect(page.getByRole('alert')).toHaveText('Your account does not have access to this application.');
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('link', { name: 'Sign in', exact: true })).toBeVisible();

  const response = await page.request.get('/api/v1/session');
  expect(await response.json()).toEqual({ authenticated: false, displayName: null });

  await context.addCookies([issuerSession]);
  await page.goto('/portal/');
  await page.getByRole('link', { name: 'Sign in', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
});

test('Global Admin requires TOTP before granting application access', async ({ page }, info) => {
  await page.goto('/global-admin/');
  await expect(page.getByRole('heading', { name: 'Global administration' })).toBeVisible();
  await checkAccessibility(page);
  await submitPassword(page, adminFixture);
  await expect(page.getByRole('heading', { name: 'Verify your sign-in' })).toBeVisible();

  const access = await page.request.get('/api/v1/session/access?app=globalAdmin');
  expect(access.status()).toBe(401);
  await page.getByLabel('Authenticator code').fill(authenticatorCode(process.env.FOUNDATION_BROWSER_TOTP));
  await page.getByRole('button', { name: 'Continue' }).click();
  await expect(page.getByRole('status')).toHaveText('Signed in as Foundation admin');
  await page.screenshot({ path: info.outputPath('global-admin.png') });
});
