import test from 'node:test';
import assert from 'node:assert/strict';
import { readdir, readFile, stat } from 'node:fs/promises';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const docsRoot = fileURLToPath(new URL('../docs/', import.meta.url));
const statuses = ['draft', 'active', 'decision-pending', 'decided', 'documented', 'archived'];
const phases = ['informational', 'shaping', 'testing', 'decision-ready'];

test('all workbench descriptors use Studio-compatible metadata', async () => {
  const files = (await readdir(docsRoot, { recursive: true, withFileTypes: true }))
    .filter(entry => entry.name === 'workbench.json' && entry.isFile())
    .map(entry => join(entry.parentPath, entry.name));
  assert.ok(files.length > 0, 'No workbench descriptors found');

  for (const file of files) {
    const label = relative(docsRoot, file);
    const descriptor = JSON.parse(await readFile(file, 'utf8'));
    assert.equal(descriptor.schemaVersion, 1, `${label}: schemaVersion`);
    for (const field of ['id', 'title', 'summary', 'entrypoint', 'updatedAt']) {
      assert.ok(typeof descriptor[field] === 'string' && descriptor[field].trim(),
        `${label}: missing or invalid ${field}`);
    }
    assert.ok(statuses.includes(descriptor.status), `${label}: unsupported status '${descriptor.status}'`);
    assert.ok(phases.includes(descriptor.phase), `${label}: unsupported phase '${descriptor.phase}'`);
    assert.ok((await stat(resolve(dirname(file), descriptor.entrypoint))).isFile(),
      `${label}: entrypoint must be a file`);

    for (const task of descriptor.implementationTasks ?? []) {
      assert.notEqual(typeof task.acceptanceScope, 'string', `${label}: string acceptanceScope in '${task.title}'`);
    }
  }
});
