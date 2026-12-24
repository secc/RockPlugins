// Signs in through the OAuth login block with a wrong and then the right password.
const { config, browse, blockUrl } = require('../lib');
module.exports = async base => {
    const url = await blockUrl(base, 'OAuth/Login.ascx', 'public');
    await browse(base, async (page, context) => {
        for (const right of [false, true]) {
            await page.goto(url + '?ReturnUrl=%2Fpage%2F12');
            await page.locator('input[id$=tbUserName]').fill(config.login.userName);
            await page.locator('input[id$=tbPassword]').fill(right ? config.login.password : 'not-the-password');
            await page.locator('[id$=btnLogin]').first().click();
            await page.waitForTimeout(3000);
            const messages = page.url().startsWith(url) ? await page.$$eval('.alert', all => all.filter(e => e.offsetParent).map(e => e.innerText.trim())) : [];
            console.log(`${right ? 'right' : 'wrong'} password: at ${new URL(page.url()).pathname.replace(/\d{7}/, 'BLOCK')}, message "${messages.join(' ')}"`);
            console.log('  cookies ' + (await context.cookies()).map(c => c.name).sort().join(', '));
        }
    }, { signIn: false });
};
