// Sub-folder hosting: paths that leave the router are prefixed with the server's <base href>.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { appUrl, BASE_PATH } from '../../src/lib/basePath.ts';

test('no document (and no <base>) means the site root', () => {
  assert.equal(BASE_PATH, '');
  assert.equal(appUrl('/api/v1/session'), '/api/v1/session');
});

test('app-root paths get the base path; absolute URLs pass through', () => {
  assert.equal(appUrl('/api/v1/queries/3/export', '/reports'), '/reports/api/v1/queries/3/export');
  assert.equal(appUrl('images/logo.png', '/reports'), '/reports/images/logo.png');
  assert.equal(appUrl('https://cdn.example.com/brand.css', '/reports'), 'https://cdn.example.com/brand.css');
  assert.equal(appUrl('//cdn.example.com/brand.css', '/reports'), '//cdn.example.com/brand.css');
  assert.equal(appUrl('data:image/png;base64,AAAA', '/reports'), 'data:image/png;base64,AAAA');
});
