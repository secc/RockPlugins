// Loads every SECC block on an empty page, on an internal and a public site, and prints what goes wrong:
// the exception, or the errors and warnings the block shows.
const { mask, browse, probe, blockPages } = require('../lib');

function problem({ id, status, html, path }, exception) {
    // Rock 1.16 shows its error page and Rock 19 shows the exception in the block, so compare the exception itself.
    if (status >= 500 || /Server Error in|<title>\s*(Rock - )?Error/.test(html) || /Exception in [\s\S]{0,300}Stack Trace/.test(html.replace(/<[^>]+>/g, ' '))) {
        return 'throws ' + mask(exception || 'an unknown exception').slice(0, 300);
    }

    if (path !== '/page/' + id) {
        return 'goes to ' + path;
    }

    const file = /The file (?:&#39;|')[^<]*?(?:&#39;|') does not exist/.test(html);
    if (file || !/block-instance/.test(html)) {
        return file || /does not exist/.test(exception) ? 'the block file does not exist' : 'no block on the page' + (exception ? ', ' + mask(exception).slice(0, 300) : '');
    }

    for (const match of html.matchAll(/<div[^>]*class="[^"]*(alert-(?:danger|warning)|has-error|error-notification)[^"]*"[^>]*>([\s\S]{0,900})/g)) {
        if (!/display:\s*none/.test(match[0].slice(0, 300))) {
            const text = match[2].replace(/<[^>]*(>|$)/g, ' ').replace(/\s+/g, ' ').replace(/ Section A .*/, '').trim();
            return 'shows ' + mask(text.slice(0, 200));
        }
    }

    return '';
}

async function load(base, site, context) {
    // Some blocks sign the user out, so every page gets its own copy of the signed-in session.
    const signedIn = await context.storageState();
    const waiting = await blockPages(base, site + '&watch=1');
    const answers = [];
    await Promise.all([...Array(4)].map(async () => {
        for (let next = waiting.shift(); next; next = waiting.shift()) {
            const own = await context.browser().newContext({ storageState: signedIn });
            const answer = await own.request.get(base + '/page/' + next.id, { timeout: 170000 });
            answers.push({ ...next, status: answer.status(), html: await answer.text(), path: new URL(answer.url()).pathname });
            await own.close();
        }
    }));

    const [state, ...thrown] = (await probe(base, 'pages.aspx?do=exceptions')).trim().split('\n');
    if (state !== 'watched') { return null; }
    const exceptions = new Map(thrown.map(line => [line.slice(0, line.indexOf('|')), line.slice(line.indexOf('|') + 1)]));
    return answers.map(a => `${site} ${a.name}: ${problem(a, exceptions.get(a.id)) || 'loads'}`);
}

module.exports = base => browse(base, async (page, context) => {
    for (const site of ['internal', 'public']) {
        // ASP.NET restarts a site after many compiles, and the pages are only in memory. The next try finds the blocks compiled.
        let lines = null;
        for (let tries = 0; !lines && tries < 3; tries++) { lines = await load(base, site, context); }
        if (!lines) { throw new Error('The site kept restarting'); }
        console.log(lines.sort().join('\n'));
    }
});
