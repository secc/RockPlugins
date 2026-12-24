// node run-check.js <check> <site address>   Prints the check's lines. Used by run.ps1.
const [, , name, base] = process.argv;
const check = require('./checks/' + name);
const missing = check.needs ? check.needs() : true;
if (typeof missing === 'string') {
    console.error('skipped: fill in ' + missing + ' in config.local.json');
    process.exit(3);
}

check(base).then(() => process.exit(0), error => {
    console.error('failed: ' + error.message.split('\n').slice(0, 4).join('\n'));
    process.exit(1);
});
