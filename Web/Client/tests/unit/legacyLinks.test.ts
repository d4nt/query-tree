import { test } from 'node:test';
import assert from 'node:assert/strict';
import { legacyReportRoute } from '../../src/lib/legacyLinks.ts';

test('a numeric legacy report id maps to the SPA report route', () => {
  assert.equal(legacyReportRoute('42'), '/reports/42');
  assert.equal(legacyReportRoute('007'), '/reports/7');
});

test('anything else is not a report link', () => {
  assert.equal(legacyReportRoute(undefined), null);
  assert.equal(legacyReportRoute(''), null);
  assert.equal(legacyReportRoute('abc'), null);
  assert.equal(legacyReportRoute('1234567890'), null);
});
