// Registration detail: view, payments, edit and save, and the form for a new registration.
// Uses the registration ids in the config; the last one is edited and put back.
const { config, mask, browse, probe, blockUrl } = require('../lib');
module.exports = async base => {
    const url = await blockUrl(base, 'Event/RegistrationDetail.ascx') + '?RegistrationId=';
    await browse(base, async page => {
        const open = async id => { await page.goto(url + id); await page.idle(); };
        const print = async title => console.log(`=== ${title}\n${mask(await page.text())}`);
        for (const id of config.registrationIds) {
            await open(id);
            await print('view');
        }

        const id = config.registrationIds.at(-1);
        await page.press('PaymentDetails');
        await print('payments');
        await open(id);
        await page.press('_btnEdit$|_lbEdit$');
        await print('edit');
        const email = 'input[id$=ebConfirmationEmail]';
        const before = await page.inputValue(email);
        await page.fill(email, 'upgradecheck@example.com');
        await page.press('_btnSave$|_lbSave$');
        await open(id);
        console.log('=== email saved: ' + (await page.text()).includes('upgradecheck@example.com'));
        await page.press('_btnEdit$|_lbEdit$');
        await page.fill(email, before);
        await page.press('_btnSave$|_lbSave$');
        console.log('=== email put back: ' + (await page.text()).includes(before));

        // Not saved. The template's registration attribute must be on the form.
        try {
            const instanceId = await probe(base, 'registration.aspx?do=setup&registration=' + id);
            await open('0&RegistrationInstanceId=' + instanceId.trim());
            await print('new registration');
        } finally {
            await probe(base, 'registration.aspx?do=clear');
        }
    });
};
module.exports.needs = () => config.registrationIds?.length || 'registrationIds';
