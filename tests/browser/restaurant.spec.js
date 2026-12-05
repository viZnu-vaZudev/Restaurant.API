import { expect, test } from '@playwright/test';
import { checkAccessibility, csrf, restaurantOwner } from './fixture.js';

const ownerEmail = 'profiles@restaurant.example.test';

test('An owner saves and reopens restaurant and branch profiles', async ({ page }, info) => {
  const request = page.request;
  const tenantId = await restaurantOwner(page, ownerEmail, 'Restaurant profile fixture');
  const branch = await request.post(`/api/v1/saas/owner/tenants/${tenantId}/branches`, {
    headers: await csrf(request), data: { name: 'Profile test branch' },
  });
  expect(branch.ok()).toBe(true);

  await page.reload();
  await page.getByRole('button', { name: 'Restaurant profile', exact: true }).click();
  await page.getByLabel(/^Address\b/).fill('42 Market Road');
  await page.getByLabel(/^Welcome message\b/).fill('Welcome to our Market Road restaurant');
  await expect(page.getByRole('heading', { name: 'Branding preview' })).toBeVisible();
  await expect(page.getByText('Welcome to our Market Road restaurant', { exact: true })).toBeVisible();
  await expect(page.getByLabel(/^Address\b/)).toHaveValue('42 Market Road');
  await page.getByRole('button', { name: 'Save profile', exact: true }).click();
  await expect(page.getByText('Profile saved.', { exact: true })).toBeVisible();
  const saved = await request.get(`/api/v1/restaurant/tenants/${tenantId}/profile`);
  expect(saved.ok()).toBe(true);
  expect((await saved.json()).address).toBe('42 Market Road');

  await page.reload();
  await page.getByRole('button', { name: 'Restaurant profile', exact: true }).click();
  await expect(page.getByLabel(/^Address\b/)).toHaveValue('42 Market Road');
  await expect(page.getByLabel(/^Welcome message\b/)).toHaveValue('Welcome to our Market Road restaurant');
  await checkAccessibility(page);
  await page.screenshot({ path: info.outputPath('restaurant-profile.png') });

  await page.getByRole('button', { name: 'Branch profiles', exact: true }).click();
  await page.getByLabel('Branch', { exact: true }).selectOption({ label: 'Profile test branch' });
  await page.getByLabel(/^Address\b/).fill('18 Riverside Road');
  await page.getByRole('button', { name: 'Save profile', exact: true }).click();
  await expect(page.getByText('Profile saved.', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Restaurant profile', exact: true }).click();
  await expect(page.getByLabel(/^Address\b/)).toHaveValue('42 Market Road');
});
