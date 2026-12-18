// Node 22+, no npm dependencies. Supply an empty, new output path.
import { execFileSync } from 'node:child_process';
import { cpSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const repo = 'Arcueid77/Spherewright';
const releases = 'https://github.com/' + repo + '/releases/';
const destination = process.argv[2];
if (!destination) throw Error('Usage: node scripts/build-pages.mjs <new-directory>');
mkdirSync(destination);
cpSync(new URL('../docs/site/', import.meta.url), destination, { recursive: true });
const file = join(destination, 'index.html');
const html = readFileSync(file, 'utf8');

function gh(...args) {
  return JSON.parse(execFileSync('gh', args, { encoding: 'utf8', timeout: 30000 }));
}

function latest() {
  const release = gh('api', 'repos/' + repo + '/releases/latest');
  const tag = release.tag_name;
  if (release.draft || release.prerelease || !/^v\d+\.\d+\.\d+$/.test(tag)) throw Error('Unexpected release');
  const version = tag.slice(1);
  const zip = 'Spherewright-' + version + '-win-x64.zip';
  const asset = name => release.assets.find(item => item.name === name && item.state === 'uploaded');
  if (!asset(zip) || !asset('SHA256SUMS.txt') || !asset('candidate-manifest.json')) throw Error('Release incomplete');
  const manifest = gh('release', 'download', tag, '--repo', repo, '--pattern', 'candidate-manifest.json', '--output', '-');
  const pkg = manifest.packages?.['win-x64'];
  const numeric = /^\d+(?:\.\d+){2,4}$/;
  if (manifest.product !== 'Spherewright' || manifest.version !== version || manifest.releaseTag !== tag ||
      pkg?.asset !== zip || pkg.bytes !== asset(zip).size || !numeric.test(manifest.native?.version) ||
      !numeric.test(manifest.bepInExVersion)) throw Error('Manifest mismatch');
  const base = releases + 'download/' + tag + '/';
  console.log('Windows package:', tag, zip);
  return html
    .replaceAll(releases + 'latest" data-download', base + zip + '" data-download')
    .replace(releases + 'latest" data-checksums', base + 'SHA256SUMS.txt" data-checksums')
    .replace('data-version></b>', 'data-version>' + tag + '</b>')
    .replace('data-dsp>DSP', 'data-dsp>DSP ' + manifest.native.version)
    .replace('data-bep>BepInEx 5', 'data-bep>BepInEx ' + manifest.bepInExVersion);
}

// A partial release or unavailable API must never mix a ZIP with another version's metadata.
let page;
try {
  page = latest();
} catch {
  console.warn('Release metadata unavailable. Using the stable GitHub Releases link.');
  page = html;
}
if (page !== html && (page.split('-win-x64.zip" data-download').length !== 3 ||
    !page.includes('/SHA256SUMS.txt" data-checksums') || !page.includes('data-version>v'))) {
  throw Error('The website template no longer matches the release fields.');
}
writeFileSync(file, page);
