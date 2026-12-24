// node compare.js <old folder> <new folder> <check>...   Exit code 0 when everything is the same.
const fs = require('fs');
const path = require('path');
const { spawnSync } = require('child_process');
const [, , oldFolder, newFolder, ...checks] = process.argv;
const known = JSON.parse(fs.readFileSync(path.join(__dirname, 'known.json'), 'utf8'));
let failed = 0;

// Applies the known differences to one result. Returns the text and which ones were used.
function read(folder, check) {
    let text = fs.readFileSync(path.join(__dirname, folder, check + '.txt'), 'utf8').replace(/\r/g, '');
    const used = known.filter(k => k.check === check && text.includes(k.find));
    used.forEach(k => { text = text.split(k.find).join(k.replace); });
    return { text, used };
}

const compared = path.join(__dirname, 'results', 'compared');
for (const check of checks) {
    const before = read(oldFolder, check);
    const after = read(newFolder, check);
    const files = [['old', before], ['new', after]].map(([name, result]) => {
        fs.mkdirSync(path.join(compared, name), { recursive: true });
        const file = path.join(compared, name, check + '.txt');
        fs.writeFileSync(file, result.text);
        return file;
    });

    const problem = [before, after].map(r => /^\((skipped|failed)[\s\S]*\)\s*$/m.exec(r.text)).find(Boolean);
    const lines = before.text.trim().split('\n').length;
    if (problem && problem[1] === 'skipped') {
        console.log(`${check}: ${problem[0].trim()}`);
        continue;
    }

    if (!problem && before.text === after.text && before.text.trim()) {
        console.log(`${check}: same (${lines} lines)`);
    } else {
        failed++;
        console.log(`${check}: ${problem ? 'DID NOT FINISH' : 'DIFFERENT'}`);
        const diff = spawnSync('git', ['diff', '--no-index', '--no-color', '--unified=2', ...files], { encoding: 'utf8' }).stdout;
        console.log(diff.split('\n').slice(4).filter(l => !l.startsWith('\\')).join('\n').trimEnd());
    }

    new Set([...before.used, ...after.used].map(k => k.reason)).forEach(reason => console.log(`  known difference: ${reason}`));
    const threw = after.text.split('\n').filter(l => /^\s+threw = /.test(l)).length;
    if (threw) {
        console.log(`  ${threw} case(s) threw an exception on the new site, see results/new/${check}.txt`);
    }
}

process.exit(failed ? 1 : 0);
