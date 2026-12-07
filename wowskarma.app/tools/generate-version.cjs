const { execFileSync } = require('node:child_process');
const { writeFileSync } = require('node:fs');
const { resolve } = require('node:path');

const root = resolve(__dirname, '../..');
const informationalVersion = execFileSync('dotnet', [
  'tool', 'run', 'nbgv', '--', 'get-version', '-v', 'AssemblyInformationalVersion',
], { cwd: root, encoding: 'utf8' }).trim();

// Match the API's display version, which omits assembly build metadata.
const [version] = informationalVersion.split('+');
writeFileSync(resolve(__dirname, '../src/environments/version.generated.json'), JSON.stringify({ version }));
