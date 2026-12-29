import { randomUUID } from 'node:crypto';
import { expect, test } from '@playwright/test';
import { submitPassword, submitAuthenticator, checkAccessibility, openSignIn, submitIdentityForm, authenticatorCode, restaurantOwner, csrf, verificationCode } from './fixture.js';

async function navigate(page, label) {
  await expect(page.getByRole('button',{name:/Menu$/,includeHidden:true})).toBeAttached();
  const menu = page.getByRole('button', {name:/Menu$/});
  if (await menu.isVisible()) {
    await menu.click();
    await page.getByRole('dialog',{name:'Administration navigation'}).getByRole('button',{name:label,exact:true}).click();
  } else await page.getByRole('complementary',{name:'Global Admin sidebar'}).getByRole('button',{name:label,exact:true}).click();
}

test('Global Admin uses real HTTPS password and MFA and retains the UI destination', async ({page,context}, info) => {
  test.setTimeout(600_000);
  await page.goto('/global-admin/?qa=redirect');
  const uiOrigin = new URL(page.url()).origin;
  await page.screenshot({path:info.outputPath('login-entry-mobile.png'),fullPage:true});
  await submitPassword(page, process.env.GLOBAL_ADMIN_BROWSER_EMAIL ?? 'admin@foundation.example.test');
  await expect(page.getByRole('heading', {name:'Verify your sign-in'})).toBeVisible();
  await page.screenshot({path:info.outputPath('mfa-mobile.png'),fullPage:true});
  await submitAuthenticator(page);
  await expect(page).toHaveURL(uiOrigin+'/global-admin/?qa=redirect');
  await expect(page.getByRole('heading', {name:'Global overview',exact:true})).toBeVisible();
  await page.reload();
  await expect(page.getByRole('heading', {name:'Global overview',exact:true})).toBeVisible();
  const dashboard = await (await page.request.get('/api/v1/saas/admin/dashboard')).json();
  expect(dashboard.expenseDataAvailable).toBe(false);
  for (const theme of ['light','dark']) {
  if (theme === 'dark') await page.getByRole('button',{name:'Dark mode',exact:true}).click();
  for (const viewport of [{width:320,height:740},{width:390,height:844},{width:768,height:1024},{width:1024,height:768},{width:1440,height:900},{width:1920,height:1080},{width:844,height:390}]) {
    await page.setViewportSize(viewport);
    for (const label of ['Overview','Tenants and branches','Plans','Billing','Revenue & costs','Reports','Settings','Support and announcements','Audit and permissions']) {
      await navigate(page, label);
      await expect(page.getByText('Refreshing platform records…')).not.toBeVisible();
      await expect(page.locator('[aria-busy=true]')).toHaveCount(0);
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), `${label} overflow at ${viewport.width}`).toBe(true);
      if (viewport.width === 390) await checkAccessibility(page);
      const tabs = page.getByRole('tab');
      for (let i=0; i<await tabs.count(); i++) {
        await tabs.nth(i).click();
        expect(await page.evaluate(()=>document.documentElement.scrollWidth <= innerWidth), `${label} inner tab ${i} ${theme} ${viewport.width}`).toBe(true);
      }
      if ([390,768,1440].includes(viewport.width)) await page.screenshot({path:info.outputPath(`${theme}-${label.replaceAll(/[^a-zA-Z]/g,'-')}-${viewport.width}.png`),fullPage:true});
    }
    await navigate(page, 'Overview');
    await expect(page.locator('[aria-busy=true]')).toHaveCount(0);
    await page.screenshot({path:info.outputPath(`${theme}-overview-${viewport.width}.png`),fullPage:true});
  }
  }
  await page.getByRole('button',{name:'Light mode',exact:true}).click();
});

test('Global Admin retains real record actions, payment verification, exports and logout', async ({page,context},info) => {
  test.setTimeout(300_000);
  await page.goto('/global-admin/');
  const uiOrigin=new URL(page.url()).origin;
  await submitPassword(page,process.env.GLOBAL_ADMIN_BROWSER_EMAIL ?? 'admin@foundation.example.test');
  await submitAuthenticator(page);
  await expect(page.getByRole('heading',{name:'Global overview',exact:true})).toBeVisible();
  await page.setViewportSize({width:320,height:740});
  const menu = page.getByRole('button',{name:/Menu$/});
  await menu.click();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog',{name:'Administration navigation'})).not.toBeVisible();
  await expect(menu).toBeFocused();
  await menu.click();
  await page.mouse.click(319, 400);
  await expect(page.getByRole('dialog',{name:'Administration navigation'})).not.toBeVisible();
  await expect(menu).toBeFocused();
  const welcomeHeading = page.locator('#dashboard-title');
  const originalHeading = await welcomeHeading.textContent();
  await welcomeHeading.evaluate(element=>element.textContent='administrator.with.an.extremely.long.unbroken.identifier@example.invalid');
  expect(await page.evaluate(()=>document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  await welcomeHeading.evaluate((element,text)=>element.textContent=text,originalHeading);
  await page.setViewportSize({width:390,height:844});
  await page.keyboard.press('Tab');
  expect(await page.evaluate(()=>document.activeElement?.matches(':focus-visible'))).toBe(true);
  await navigate(page, 'Plans');
  await expect(page.locator('[aria-busy=true]')).toHaveCount(0);
  const plans = page.getByRole('region',{name:'Commercial plans',exact:true});
  await plans.getByLabel('Search Commercial plans').fill('qa-no-such-plan-unique');
  await plans.getByRole('button',{name:'Apply filters',exact:true}).click();
  await expect(plans.getByText('No records match these filters.')).toBeVisible();
  await page.reload();
  await expect(page.getByLabel('Search Commercial plans')).toHaveValue('qa-no-such-plan-unique');
  await page.getByText('Create a plan',{exact:true}).first().focus();
  await page.keyboard.press('Enter');
  await page.getByRole('button',{name:'Create plan',exact:true}).click();
  await expect(page.getByText('Correct the highlighted fields before continuing.')).toBeVisible();
  const planName = `QA integrated ${Date.now()}`;
  for (const [field,value] of Object.entries({name:planName,tier:'QA',price:'123.45',trialDays:'14',features:'reports',limits:'aiRequests=50'})) await page.locator('#admin-create-plan-'+field).fill(value);
  await page.locator('#admin-create-plan-billingCycle').selectOption('monthly');
  await page.locator('#admin-create-plan-active').selectOption('true');
  await page.getByRole('button',{name:'Create plan',exact:true}).click();
  await expect(page.getByText('Saved.',{exact:true})).toBeVisible();
  const persisted = await (await page.request.get('/api/v1/saas/admin/plans/page?search='+encodeURIComponent(planName))).json();
  expect(persisted.items[0]).toMatchObject({name:planName,priceMinor:12345,trialDays:14});
  await page.route('**/api/v1/saas/admin/dashboard',route=>route.fulfill({status:503,contentType:'application/problem+json',body:'{}'}));
  await navigate(page, 'Overview');
  await expect(page.getByRole('button',{name:'Retry overview'})).toBeVisible();
  await page.unroute('**/api/v1/saas/admin/dashboard');
  await page.getByRole('button',{name:'Retry overview'}).click();
  await expect(page.getByRole('button',{name:'Retry overview'})).not.toBeVisible();
  await navigate(page, 'Tenants and branches');
  await expect(page.locator('[aria-busy=true]')).toHaveCount(0);
  const tenantPage = await (await page.request.get('/api/v1/saas/admin/tenants/page')).json();
  expect(tenantPage.items.length).toBeGreaterThan(0);
  const target = tenantPage.items[0];
  await page.locator('#admin-tenant').selectOption(target.id);
  const rename = page.locator('details').filter({has:page.locator('summary',{hasText:'Rename the tenant'})});
  await rename.locator('summary').click();
  await page.locator('#admin-rename-tenant-name').fill(target.name+' QA');
  await rename.getByRole('button',{name:'Save',exact:true}).click();
  await expect(rename.getByText('Saved.',{exact:true})).toBeVisible();
  expect((await (await page.request.get('/api/v1/saas/admin/tenants/page?search='+encodeURIComponent(target.name+' QA'))).json()).items.some(item=>item.id===target.id)).toBe(true);
  await page.locator('#admin-rename-tenant-name').fill(target.name);
  await rename.getByRole('button',{name:'Save',exact:true}).click();
  await expect(rename.getByText('Saved.',{exact:true})).toBeVisible();
  const exportResponse = page.waitForResponse(response=>response.url().includes('/tenants/export') && response.status()===200);
  await page.getByRole('region',{name:'Restaurants',exact:true}).getByRole('button',{name:'Print all matches / Save PDF'}).click();
  const all = await (await exportResponse).json();
  expect(all.items.length).toBe(all.total);
  await expect(page.getByText('Print preview contains all matching records. Choose Save as PDF in your browser.')).toBeVisible();
  const ownerContext=await context.browser().newContext({baseURL:uiOrigin});
  const ownerPage=await ownerContext.newPage();
  const ownerTenant=await restaurantOwner(ownerPage,`qa-ga-owner-${randomUUID()}@example.invalid`,'QA Global Admin payment restaurant');
  const ownerHeaders=await csrf(ownerPage.request);
  const ownerScope='/api/v1/saas/owner/tenants/'+ownerTenant;
  expect((await ownerPage.request.post(ownerScope+'/branches',{headers:ownerHeaders,data:{name:'QA payment branch'}})).ok()).toBe(true);
  const quoteResponse=await ownerPage.request.post(ownerScope+'/subscriptions',{headers:ownerHeaders,data:{planId:persisted.items[0].id,branchCount:1,requestId:randomUUID()}});
  expect(quoteResponse.ok()).toBe(true);
  const quote=await quoteResponse.json();
  const paymentResponse=await ownerPage.request.post(ownerScope+'/payments',{headers:ownerHeaders,data:{subscriptionId:quote.id,reference:'qa-ga-'+randomUUID(),requestId:randomUUID()}});
  expect(paymentResponse.ok()).toBe(true);
  const payment=await paymentResponse.json();
  expect(payment.status).toBe('pending');
  await ownerContext.close();
  expect(payment).toBeTruthy();
  await page.reload();
  await navigate(page, 'Billing');
  await expect(page.locator('[aria-busy=true]')).toHaveCount(0);
  await page.locator('#admin-tenant').selectOption(ownerTenant);
  await expect(page.locator('[aria-busy=true]')).toHaveCount(0);
  const review=page.locator('details').filter({has:page.locator('summary',{hasText:'Verify a subscription payment'})});
  await review.locator('summary').click();
  await page.locator('#admin-payment-review-paymentId').selectOption(payment.id);
  await page.locator('#admin-payment-review-approved').selectOption('true');
  await page.locator('#admin-payment-review-reason').fill('QA pending payment verification check');
  await review.getByRole('button',{name:'Record verification',exact:true}).click();
  await expect(review.getByRole('button',{name:'Confirm Record verification',exact:true})).toBeVisible();
  await review.getByRole('button',{name:'Confirm Record verification',exact:true}).click();
  await expect(review.getByText('Saved.',{exact:true})).toBeVisible();
  const samePayment=(await (await page.request.get('/api/v1/saas/admin/payments/page?search='+encodeURIComponent(payment.reference))).json()).items.find(item=>item.id===payment.id);
  expect(samePayment).toMatchObject({status:'verified',amountMinor:payment.amountMinor});
  await navigate(page, 'Reports');
  await expect(page.locator('[aria-busy=true]')).toHaveCount(0);
  for(const format of ['csv','pdf']) {
    const response=await page.request.get('/api/v1/saas/admin/reports/revenue/export?format='+format);
    expect(response.status()).toBe(200);
    expect(response.headers()['content-type']).toContain(format==='csv'?'text/csv':'application/pdf');
    if(format==='pdf') expect((await response.body()).subarray(0,5).toString()).toBe('%PDF-');
  }
  await navigate(page, 'Overview');
  await expect(page.locator('[aria-busy=true]')).toHaveCount(0);
  await checkAccessibility(page);
  await page.getByRole('button',{name:'Dark mode',exact:true}).click();
  await checkAccessibility(page);
  const revokedCookies = await context.cookies();
  if (await page.getByRole('button',{name:/Menu$/}).isVisible()) {
    await page.getByRole('button',{name:/Menu$/}).click();
    await page.getByRole('dialog',{name:'Administration navigation'}).getByRole('button',{name:'Sign out',exact:true}).click();
  } else await page.getByRole('region',{name:'Session',exact:true}).getByRole('button',{name:'Sign out',exact:true}).click();
  await expect(page.getByRole('link',{name:'Sign in',exact:true})).toBeVisible();
  expect((await (await page.request.get('/api/v1/session')).json()).authenticated).toBe(false);
  await context.addCookies(revokedCookies);
  await page.reload();
  await expect(page.getByRole('link',{name:'Sign in',exact:true})).toBeVisible();
  expect((await (await page.request.get('/api/v1/session')).json()).authenticated).toBe(false);
  await page.screenshot({path:info.outputPath('signed-out390.png'),fullPage:true});
});


test('Global Admin enforces explicit navigation and API permissions', async ({page}) => {
  await page.goto('/global-admin/');
  await openSignIn(page);
  await submitIdentityForm(page,async()=>{
    await page.getByLabel('Email address').fill(process.env.GLOBAL_ADMIN_SUPPORT_EMAIL ?? 'qa-saas-support@example.invalid');
    await page.getByLabel('Password').fill(process.env.FOUNDATION_SUPPORT_PASSWORD);
  });
  await submitIdentityForm(page,async()=>{
    await page.getByLabel('Authenticator code').fill(authenticatorCode(process.env.FOUNDATION_SUPPORT_TOTP));
  });
  await page.setViewportSize({width:320,height:740});
  await page.getByRole('button',{name:/Menu$/}).click();
  await expect(page.getByRole('dialog').getByRole('button',{name:'Support and announcements',exact:true})).toBeVisible();
  expect(await page.evaluate(()=>document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  for(const label of ['Overview','Tenants and branches','Plans','Billing','Revenue & costs','Reports','Settings','Audit and permissions']) await expect(page.getByRole('button',{name:label,exact:true})).toHaveCount(0);
  for(const route of ['dashboard','tenants/page','plans/page','subscriptions/page','payments/page','reports/revenue','tenants/export','reports/revenue/export']) expect((await page.request.get('/api/v1/saas/admin/'+route)).status()).toBe(403);
});

test('Global Admin permission selector fits 320px and restores keyboard focus', async ({page,request},info) => {
  test.setTimeout(120_000);
  await page.setViewportSize({width:320,height:740});
  await page.goto('/global-admin/');
  await submitPassword(page, process.env.GLOBAL_ADMIN_BROWSER_EMAIL ?? 'admin@foundation.example.test');
  await submitAuthenticator(page);
  await navigate(page,'Audit and permissions');
  await page.getByRole('tab',{name:'Permissions',exact:true}).click();
  const email=process.env.GLOBAL_ADMIN_BROWSER_EMAIL ?? 'admin@foundation.example.test';
  await page.getByLabel('Search administrators by name, email or ID').fill(email);
  await page.getByRole('button',{name:'Search',exact:true}).click();
  await page.getByRole('list',{name:'Administrator directory'}).getByRole('button').first().click();
  const trigger=page.getByRole('button',{name:/^Select permissions/});
  await trigger.click();
  const dialog=page.getByRole('dialog',{name:'Select permissions',exact:true});
  await expect(dialog).toBeVisible();
  const bounds=await dialog.boundingBox();
  expect(bounds.x).toBeGreaterThanOrEqual(0);
  expect(bounds.x+bounds.width).toBeLessThanOrEqual(320);
  expect(bounds.y+bounds.height).toBeLessThanOrEqual(740);
  await checkAccessibility(page);
  await page.screenshot({path:info.outputPath('permission-dialog320.png'),fullPage:true});
  await page.keyboard.press('Escape');
  await expect(dialog).not.toBeVisible();
  await expect(trigger).toBeFocused();
  const paginationPrefix='QA pagination '+randomUUID();
  const signupHeaders=await csrf(request);
  for(let index=0;index<6;index++) {
    const email='qa-pagination-'+randomUUID()+'@example.invalid';
    const signup=await request.post('/api/v1/saas/signup',{
      headers:signupHeaders,
      data:{name:paginationPrefix+' '+index,email,requestId:randomUUID()},
    });
    expect(signup.status()).toBe(204);
    let token;
    await expect.poll(async()=>{
      token=await verificationCode(email);
      return Boolean(token);
    }).toBe(true);
    const verify=await request.post('/api/v1/saas/signup/verify',{
      headers:signupHeaders,
      data:{token,displayName:'Browser pagination fixture owner',password:process.env.FOUNDATION_BROWSER_PASSWORD},
    });
    expect(verify.status()).toBe(204);
  }
  await navigate(page,'Tenants and branches');
  const tenants=page.getByRole('region',{name:'Restaurants',exact:true});
  await tenants.getByLabel('Search Restaurants').fill(paginationPrefix);
  await tenants.getByLabel('Rows per page').selectOption('5');
  await tenants.getByRole('button',{name:'Apply filters',exact:true}).click();
  await expect(tenants.locator('[role=rowgroup]').last().getByRole('row')).toHaveCount(5);
  const next=tenants.getByRole('button',{name:'Next',exact:true});
  await expect(next).toBeEnabled();
  await next.click();
  await expect(tenants.getByText(/Page 2 of/)).toBeVisible();
  await page.reload();
  await expect(page.getByRole('region',{name:'Restaurants',exact:true}).getByText(/Page 2 of/)).toBeVisible();
  await navigate(page,'Reports');
  for(const format of ['pdf','csv']) {
    const responsePromise=page.waitForResponse(response=>response.url().includes('/reports/revenue/export') && response.url().includes('format='+format));
    const downloadPromise=page.waitForEvent('download');
    await page.getByRole('button',{name:'Download revenue '+format.toUpperCase(),exact:true}).click();
    const [response,download]=await Promise.all([responsePromise,downloadPromise]);
    expect(response.status()).toBe(200);
    expect(response.headers()['content-type']).toContain(format==='pdf'?'application/pdf':'text/csv');
    expect(download.suggestedFilename()).toBe('easymenu-verified-revenue.'+format);
    const chunks=[];
    for await(const chunk of await download.createReadStream()) chunks.push(chunk);
    const bytes=Buffer.concat(chunks);
    expect(bytes.length).toBeGreaterThan(0);
    expect(bytes.equals(await response.body())).toBe(true);
    if(format==='pdf') expect(bytes.subarray(0,5).toString()).toBe('%PDF-');
  }
  for(const themeName of ['light','dark']) {
  if(themeName==='dark') await page.getByRole('button',{name:'Dark mode',exact:true}).click();
  for(const width of [320,390,1440,1920]) {
    await page.setViewportSize({width,height:1080});
    await navigate(page,'Overview');
    await expect(page.locator('[aria-busy=true]')).toHaveCount(0);
    await expect(page.getByText('Refreshing platform records…')).not.toBeVisible();
    const theme=await page.getByRole('button',{name:themeName==='dark'?'Light mode':'Dark mode',exact:true}).boundingBox();
    const refresh=await page.getByRole('button',{name:'Refresh overview',exact:true}).boundingBox();
    expect(theme.width).toBeGreaterThanOrEqual(44);
    expect(theme.height).toBeGreaterThanOrEqual(44);
    expect(theme.x+theme.width <= refresh.x || refresh.x+refresh.width <= theme.x || theme.y+theme.height <= refresh.y || refresh.y+refresh.height <= theme.y).toBe(true);
    await page.screenshot({path:info.outputPath(`final-${themeName}-overview-${width}.png`),fullPage:true});
    await navigate(page,'Plans');
    await expect(page.locator('[aria-busy=true]')).toHaveCount(0);
    expect(await page.evaluate(()=>document.documentElement.scrollWidth <= innerWidth)).toBe(true);
    await page.screenshot({path:info.outputPath(`final-${themeName}-plans-${width}.png`),fullPage:true});
  }
  }
  await page.getByRole('button',{name:'Light mode',exact:true}).click();
  await page.setViewportSize({width:320,height:740});
  await navigate(page,'Audit and permissions');
  await page.getByRole('tab',{name:'Permissions',exact:true}).click();
  await navigate(page,'Overview');
  await page.getByRole('button',{name:'Audit log',exact:true}).click();
  await expect(page.getByRole('tab',{name:'Audit log',exact:true})).toHaveAttribute('aria-selected','true');
  await expect(page.getByRole('tab',{name:'Permissions',exact:true})).toHaveAttribute('aria-selected','false');
  await page.getByRole('button',{name:/Menu$/}).click();
  await page.getByRole('dialog',{name:'Administration navigation'}).getByRole('button',{name:'Sign out',exact:true}).click();
  await expect(page.getByRole('link',{name:'Sign in',exact:true})).toBeFocused();
  expect((await (await page.request.get('/api/v1/session')).json()).authenticated).toBe(false);
});

test('Global Admin identity presentation retains explicit light and dark themes', async ({browser},info) => {
  test.setTimeout(120_000);
  for (const theme of ['light','dark']) {
    const context=await browser.newContext({baseURL:info.project.use.baseURL});
    const page=await context.newPage();
    await page.goto('/global-admin/');
    if (theme === 'dark') await page.getByRole('button',{name:'Dark mode',exact:true}).click();
    await openSignIn(page);
    await expect(page.locator('body')).toHaveClass(new RegExp('identity-global-admin'));
    await expect(page.locator('body')).toHaveClass(new RegExp('theme-explicit-'+theme));
    for(const width of [320,1440]) {
      await page.setViewportSize({width,height:900});
      await checkAccessibility(page);
      expect(await page.evaluate(()=>document.documentElement.scrollWidth <= innerWidth)).toBe(true);
      await page.screenshot({path:info.outputPath(`${theme}-login-${width}.png`),fullPage:true});
    }
    await submitIdentityForm(page,async()=>{
      await page.getByLabel('Email address').fill(process.env.GLOBAL_ADMIN_BROWSER_EMAIL ?? 'admin@foundation.example.test');
      await page.getByLabel('Password').fill(process.env.FOUNDATION_BROWSER_PASSWORD);
    });
    await expect(page.getByRole('heading',{name:'Verify your sign-in'})).toBeVisible();
    await expect(page.locator('body')).toHaveClass(new RegExp('theme-explicit-'+theme));
    for(const width of [320,1440]) {
      await page.setViewportSize({width,height:900});
      await checkAccessibility(page);
      await page.screenshot({path:info.outputPath(`${theme}-mfa-${width}.png`),fullPage:true});
    }
    await context.close();
  }
});
