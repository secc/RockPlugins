// Kids check-in on the kiosk: phone search, family, first class offered to each person, check in, then the saved attendance and labels.
// Deletes the family's check-ins of today before and after.
const { config, mask, browse, probe, blockUrl } = require('../lib');
const kiosk = config.kiosk || {};

module.exports = async base => {
    const query = `kiosk.aspx?family=${encodeURIComponent(kiosk.family)}&kiosk=${encodeURIComponent(kiosk.name)}`;
    // Clear first: it also empties the memory cache, which holds the block pages.
    await probe(base, query + '&do=clear');
    const setKiosk = await blockUrl(base, 'FamilyCheckin/AutoConfigure.ascx') + '?KioskName=' + encodeURIComponent(kiosk.name);
    try {
        await browse(base, async page => {
            const visible = selector => page.locator(selector).locator('visible=true');
            const text = async () => mask(await page.evaluate(() => document.body.innerText)).replace(/\s+/g, ' ').trim();
            await page.goto(setKiosk);
            await page.waitForTimeout(1500);
            await page.goto(base + '/page/' + kiosk.searchPageId);
            await page.waitForTimeout(1500);
            for (const digit of kiosk.phone) {
                await visible('a,button,.digit').filter({ hasText: new RegExp(`^\\s*${digit}\\s*$`) }).first().click();
            }

            await page.waitForTimeout(3000);
            const family = visible('.familyButton,a').filter({ hasText: kiosk.family });
            if (!await family.count()) {
                await visible('a').filter({ hasText: 'Search' }).first().click();
            }

            await family.first().waitFor();
            await family.first().click();
            await page.waitForTimeout(6000);
            console.log('family: ' + await text());
            const next = visible('a.btn-selectScheduleNext');
            if (await next.count()) {
                await next.first().click();
                await page.waitForTimeout(3500);
                console.log('after choosing the service: ' + await text());
            }

            // The buttons to pick a class have the person's and the schedule's guid as their id.
            const pickers = await page.$$eval('a[id]', all => all.filter(e => e.offsetParent && /[0-9a-f-]{36}[0-9a-f-]{36}$/.test(e.id) && !/[0-9a-f-]{36}[0-9a-f-]{36}[0-9a-f-]{36}$/.test(e.id)).map(e => e.id));
            console.log('people who can pick a class: ' + pickers.length);
            for (const id of pickers) {
                const button = page.locator(`[id="${id}"]`);
                if (!await button.count()) {
                    continue;
                }

                await button.first().evaluate(e => e.click());
                await page.waitForTimeout(3000);
                for (let step = 0; step < 3; step++) {
                    const picked = await page.evaluate(() => {
                        const choices = [...document.querySelectorAll('.modal a,.modal .btn')].filter(e => e.offsetParent && e.innerText.trim() && !/cancel|close|×/i.test(e.innerText));
                        const names = choices.map(e => e.innerText.trim().replace(/\s+/g, ' '));
                        if (choices.length) { choices[0].click(); }
                        return names;
                    });
                    if (!picked.length) {
                        break;
                    }

                    console.log('  choices: ' + picked.join(', '));
                    await page.waitForTimeout(2500);
                }
            }

            console.log('ready: ' + await text());
            await page.locator('a[id$=btnCheckin]').evaluate(e => e.click());
            await page.waitForTimeout(8000);
            console.log('after check-in: at ' + new URL(page.url()).pathname);
        });
        console.log((await probe(base, query)).trimEnd());
    } finally {
        await probe(base, query + '&do=clear');
    }
};
module.exports.needs = () => (kiosk.name && kiosk.searchPageId && kiosk.phone && kiosk.family ? 1 : 'kiosk');
