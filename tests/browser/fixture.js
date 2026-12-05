import { createHmac, randomUUID } from 'node:crypto';
import { readFile, readdir } from 'node:fs/promises';
import { join } from 'node:path';
import AxeBuilder from '@axe-core/playwright';
import { expect } from '@playwright/test';

export async function checkAccessibility(page) {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
    .analyze();
  expect(results.violations).toEqual([]);
}

export async function submitPassword(page, email) {
  await page.getByRole('link', { name: 'Sign in', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await page.getByLabel('Email address').fill(email);
  await page.getByLabel('Password').fill(process.env.FOUNDATION_BROWSER_PASSWORD);
  await page.getByRole('button', { name: 'Continue' }).click();
}

export function authenticatorCode(key) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  const encoded = [...key].map((character) => alphabet.indexOf(character).toString(2).padStart(5, '0')).join('');
  const bytes = Buffer.from(encoded.match(/.{8}/g).map((byte) => Number.parseInt(byte, 2)));
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30_000)));
  const digest = createHmac('sha1', bytes).update(counter).digest();
  const offset = digest.at(-1) & 15;
  return String((digest.readUInt32BE(offset) & 0x7fffffff) % 1_000_000).padStart(6, '0');
}

export async function verificationCode(email, purpose = 'signup') {
  const directory = process.env.FOUNDATION_SAAS_BROWSER_MAIL;
  for (const file of await readdir(directory)) {
    if (!file.endsWith('.json')) continue;
    const message = JSON.parse(await readFile(join(directory, file), 'utf8'));
    if (message.email === email && message.purpose === purpose) return message.token;
  }
  return undefined;
}

export async function csrf(request) {
  const response = await request.get('/api/v1/session/csrf');
  expect(response.ok()).toBe(true);
  return { 'X-CSRF-TOKEN': (await response.json()).requestToken };
}

export async function restaurantOwner(page, email, restaurantName) {
  const request = page.request;
  const headers = await csrf(request);
  const signup = await request.post('/api/v1/saas/signup', {
    headers,
    data: { name: restaurantName, email, requestId: randomUUID() },
  });
  expect(signup.status()).toBe(204);

  let token;
  await expect.poll(async () => {
    token = await verificationCode(email);
    return Boolean(token);
  }).toBe(true);
  const verify = await request.post('/api/v1/saas/signup/verify', {
    headers,
    data: { token, displayName: 'Browser fixture owner', password: process.env.FOUNDATION_BROWSER_PASSWORD },
  });
  expect(verify.status()).toBe(204);

  await page.goto('/portal/');
  await submitPassword(page, email);
  await expect(page.getByRole('region', { name: 'Session' }).getByRole('status'))
    .toHaveText('Signed in as Browser fixture owner');
  const tenants = await request.get('/api/v1/saas/owner/tenants');
  expect(tenants.ok()).toBe(true);
  const { id: tenantId } = (await tenants.json()).items[0];
  return tenantId;
}
