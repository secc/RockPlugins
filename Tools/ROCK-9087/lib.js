// Shared by the checks. Each check prints lines that must be the same on both sites.
const { chromium } = require('playwright-core');
const config = require('./config.local.json');

const mask = text => text
    .replace(/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/gi, 'GUID')
    .replace(/\d{4}-\d\d-\d\dT[\d:.]+(Z|[+-]\d\d:\d\d)?/g, 'DATE')
    .replace(/\d+\/\d+\/\d{4}( \d+:\d\d(:\d\d)? [AP]M)?/g, 'DATE');

// Runs one check in Chrome, signed in unless told otherwise. Requests to other computers are blocked.
async function browse(base, run, { signIn = true } = {}) {
    const browser = await chromium.launch({ channel: 'chrome', headless: true });
    try {
        const context = await browser.newContext({ viewport: { width: 1400, height: 1000 } });
        await context.route(url => !url.href.startsWith(base), route => route.abort());
        if (signIn) {
            const answer = await context.request.post(base + '/api/Auth/Login', { data: { Username: config.login.userName, Password: config.login.password, Persisted: true }, timeout: 120000 });
            if (!answer.ok()) {
                throw new Error('Could not sign in: ' + answer.status());
            }
        }

        const page = await context.newPage();
        page.setDefaultTimeout(30000);
        page.on('dialog', dialog => dialog.dismiss());
        page.on('pageerror', error => console.log('script error: ' + mask(error.message.split('\n')[0])));
        const helpers = {
            // Waits for ASP.NET partial postbacks to finish.
            idle: async () => {
                await page.waitForTimeout(300);
                await page.waitForFunction(() => !window.Sys || !Sys.WebForms || !Sys.WebForms.PageRequestManager.getInstance().get_isInAsyncPostBack());
                await page.waitForTimeout(400);
            },
            // Clicks the first visible link or button whose id matches.
            press: async pattern => {
                const found = await page.$$eval('a,button,input[type=submit]', (all, source) => {
                    const match = all.find(e => e.offsetParent && new RegExp(source).test(e.id));
                    if (match) { match.click(); }
                    return !!match;
                }, pattern);
                if (!found) {
                    throw new Error('Nothing to press: ' + pattern);
                }
                await page.waitForTimeout(800);
                await page.idle();
            },
            text: () => page.evaluate(() => (document.querySelector('#content, main, form') || document.body).innerText
                .replace(/[ \t]+/g, ' ').replace(/\n\s*\n+/g, '\n').replace(/Page Load Time[\s\S]*$/, ''))
        };
        try {
            await run(Object.assign(page, helpers), context);
        } catch (error) {
            const shown = await page.text().catch(() => '');
            const target = (/waiting for .*/.exec(error.message) || [''])[0].replace(/\x1b\[\d+m/g, '');
            error.message = error.message.split('\n')[0] + ` ${target}\n  at ${page.url()}, which shows: ${shown.replace(/\s+/g, ' ').slice(0, 400)}`;
            throw error;
        }
    } finally {
        await browser.close();
    }
}

// Asks one of the probe pages. Anything but plain text from the probe is a failure.
async function probe(base, page) {
    const answer = await fetch(base + '/upgrade-check/' + page, { signal: AbortSignal.timeout(290000) });
    const text = await answer.text();
    if (!answer.ok || !/^text\/plain/.test(answer.headers.get('content-type'))) {
        const reason = /(Compiler|Parser) Error Message: <\/b>([^<]+)/.exec(text);
        throw new Error(page + ' answered ' + answer.status + (reason ? ': ' + reason[2] : ''));
    }
    return text;
}

// Makes a page for every SECC block and returns [{ id, name }]. site is internal or public.
async function blockPages(base, site = 'internal') {
    return (await probe(base, 'pages.aspx?site=' + site)).trim().split('\n').map(line => {
        const [id, name] = line.split('|');
        return { id, name };
    });
}

async function blockUrl(base, name, site) {
    const found = (await blockPages(base, site)).find(p => p.name.includes(name));
    if (!found) {
        throw new Error('Block not found: ' + name);
    }
    return base + '/page/' + found.id;
}

module.exports = { config, mask, browse, probe, blockPages, blockUrl };
