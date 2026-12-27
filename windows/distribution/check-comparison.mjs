// Read-only verification of the review index. No Swift, git, network or Windows runtime needed.
import { readFileSync, readdirSync, existsSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { dirname, resolve, relative, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const win = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const doc = 'docs/comparison.md';
const read = path => readFileSync(resolve(win, path), 'utf8').replace(/\r\n/g, '\n');
const md = read(doc);
const errors = [];
const check = (ok, why) => { if (!ok) errors.push(why); };
const version = read('../app/VERSION').trim();
const preview = read('ReverieWin/ReverieWin.csproj').match(/<Version>([^<]+)<\/Version>/)?.[1];
check(md.includes('macOS v' + version + ' ') && md.includes('Windows ' + preview + ' '),
    'Review release versions: ' + version + ' / ' + preview);

function* swiftFiles(folder) {
    for (const item of readdirSync(folder, {withFileTypes: true})) {
        const path = resolve(folder, item.name);
        if (item.isDirectory()) yield* swiftFiles(path);
        else if (item.name.endsWith('.swift')) yield path;
    }
}
const sourceDir = resolve(win, '../app/Sources');
const swift = [...swiftFiles(sourceDir)];
const digest = createHash('sha256');
for (const path of swift.map(p => relative(sourceDir, p).split(sep).join('/')).sort())
    digest.update(path).update('\0').update(read('../app/Sources/' + path)).update('\0');
const current = digest.digest('hex');
check(md.includes('<!-- app/Sources Swift SHA-256 (LF): ' + current + ' -->'),
    'Review upstream source changes before updating the comparison. Current SHA-256: ' + current);
const links = new Set();
for (const match of md.matchAll(/\]\(([^)#]+)\)/g)) {
    const href = match[1];
    if (/^https?:\/\//.test(href)) continue;
    const path = resolve(win, 'docs', href);
    check(existsSync(path), 'Missing link target: ' + href);
    links.add(path);
}
for (const path of swift)
    check(links.has(path), 'Compare upstream source: ' + relative(sourceDir, path).split(sep).join('/'));
for (const file of ['README.md', '../README.zh-CN.md', 'docs/port.md', 'showcase/index.html', '../docs/模块地图.md'])
    check(read(file).includes('comparison.md'), 'Missing comparison entry: ' + file);

// Both enums currently use plain comma-separated names. Fail closed on a different declaration.
const swiftEnum = read('../app/Sources/UI/BoardModel.swift').match(/enum WidgetKind:[^{]+\{([\s\S]+?)\n\}/)?.[1] ?? '';
const macKinds = [...swiftEnum.matchAll(/^\s*case ([\w, ]+)$/gm)].flatMap(m => m[1].split(',').map(s => s.trim()));
const winEnum = read('ReverieWin/Services/BoardModel.cs').match(/enum WidgetKind\s*\{([^}]+)\}/)?.[1] ?? '';
const winKinds = new Set(winEnum.split(',').map(s => s.trim()));
const listed = [...md.matchAll(/^\| `(\w+)` \|/gm)].map(m => m[1]);
check(macKinds.length > 0 && listed.length === macKinds.length, 'Review widget count or enum syntax');
for (const kind of macKinds) {
    check(listed.filter(name => name === kind).length === 1, 'Check comparison row: ' + kind);
    check(winKinds.has(kind), 'Check Windows mapping: ' + kind);
}
if (errors.length) {
    console.error(errors.join('\n'));
    process.exitCode = 1;
} else {
    console.log('OK ' + swift.length + ' Swift sources, ' + listed.length + ' widget names, ' +
        links.size + ' local targets, 5 entry points. Source index only, not a behavior test.');
}
