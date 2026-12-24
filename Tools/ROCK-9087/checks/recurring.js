// Adds a recurring SMS communication in its block, opens it again, then deletes it.
const { browse, probe, blockUrl } = require('../lib');
module.exports = async base => {
    const url = await blockUrl(base, 'RecurringCommunicationsDetail.ascx');
    try {
        const setup = await probe(base, 'recurring.aspx?do=setup');
        await browse(base, async page => {
            const number = 'select[id$=pnpPhoneNumber]';
            await page.goto(url);
            await page.idle();
            await page.fill('input[id$=tbName]', 'Upgrade check');
            await page.$eval('[id$=dvpDataview_hfItemId]', (e, id) => { e.value = id; }, /data view (\d+)/.exec(setup)[1]);
            await page.$eval('input[type=radio][id*=rblCommunicationType][value="2"]', e => e.click());
            await page.idle();
            const options = await page.$$eval(number + ' option', all => all.map(e => e.text));
            await page.selectOption(number, { label: options.find(o => o.includes('Upgrade check B')) });
            await page.fill('textarea[id$=tbSMSBody]', 'hello');
            await page.press('_btnSave$');
            const saved = await probe(base, 'recurring.aspx?do=show');
            console.log(saved.replace(/^id .*\n/gm, '').trimEnd());

            await page.goto(url + '?RecurringCommunicationId=' + /^id (\d+)/m.exec(saved)[1]);
            await page.idle();
            console.log('opened again: ' + [await page.inputValue('input[id$=tbName]'), await page.$eval(number, e => e.selectedOptions[0].text), await page.inputValue('textarea[id$=tbSMSBody]')].join(' | '));
        });
    } finally {
        await probe(base, 'recurring.aspx?do=clear');
    }
};
