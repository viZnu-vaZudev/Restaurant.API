import { expect, test } from '@playwright/test';
import { checkAccessibility, csrf, restaurantOwner } from './fixture.js';

test('An owner creates a catalog and applies a branch price override', async ({ page }, info) => {
  const tenantId = await restaurantOwner(page, 'menu@restaurant.example.test', 'Catalog fixture');
  const branchResponse = await page.request.post(`/api/v1/saas/owner/tenants/${tenantId}/branches`, {
    headers: await csrf(page.request),
    data: { name: 'Catalog test branch' },
  });
  expect(branchResponse.ok()).toBe(true);
  const { id: branchId } = await branchResponse.json();

  await page.reload();
  await page.getByRole('button', { name: 'Menu catalog', exact: true }).click();
  await page.getByRole('button', { name: 'Add category', exact: true }).click();
  await page.getByLabel('Category name').fill('Market specials');
  await page.getByRole('button', { name: 'Save category', exact: true }).click();
  await expect(page.getByText('Market specials', { exact: true }).first()).toBeVisible();

  await page.getByRole('button', { name: 'Add item', exact: true }).click();
  await page.getByLabel('Item name').fill('Market rice');
  await page.getByLabel('Category', { exact: true }).selectOption({ label: 'Market specials' });
  await page.getByLabel('Price (INR)', { exact: true }).fill('120');
  await page.getByLabel('Preparation time (minutes)', { exact: true }).fill('15');
  await page.getByRole('button', { name: 'Save item', exact: true }).click();
  await expect(page.getByText('Market rice', { exact: true }).first()).toBeVisible();

  await page.getByRole('button', { name: 'Branch menus', exact: true }).click();
  await page.getByLabel('Branch', { exact: true }).selectOption({ label: 'Catalog test branch' });
  await page.getByRole('button', { name: 'Edit overrides for Market rice' }).click();
  await page.getByLabel('Branch price (INR)', { exact: true }).fill('145');
  await page.getByRole('button', { name: 'Save overrides', exact: true }).click();
  await page.getByRole('button', { name: 'Guest catalog', exact: true }).click();
  await expect(page.getByText('Market rice', { exact: true }).first()).toBeVisible();
  const catalog = await page.request.get(`/api/v1/menu/tenants/${tenantId}/branches/${branchId}/catalog`);
  expect(catalog.ok()).toBe(true);
  expect((await catalog.json()).items.find(({ name }) => name === 'Market rice')?.price).toBe(145);
  const anonymous = await page.context().browser().newContext();
  try {
    const guest = await anonymous.newPage();
    await guest.goto(`/?tenantId=${tenantId}&branchId=${branchId}`);
    await expect(guest.getByText('Market rice', { exact: true }).first()).toBeVisible();
    await checkAccessibility(guest);
    await guest.screenshot({ path: info.outputPath('anonymous-menu.png') });
  } finally {
    await anonymous.close();
  }
  await checkAccessibility(page);
  await page.screenshot({ path: info.outputPath('branch-menu.png') });
});
