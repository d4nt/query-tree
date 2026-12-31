// Unit tests for turning results into scatter series, boxes and tooltips (src/lib/chartData.ts).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { boxStats, boxTooltipHtml, escapeHtml, pieTooltipHtml, scatterSeries } from '../../src/lib/chartData.ts';
import type { CellValue } from '../../src/lib/types.ts';

const data = (columns: string[], rows: CellValue[][]) => ({ columns, columnTypes: columns.map((c) => (c === 'region' ? 'varchar' : 'int')), rows });

test('one series per value column; rows without both numbers are left out', () => {
  const { series, points } = scatterSeries(data(['x', 'a', 'b'], [[1, 10, 20], [2, null, '21.5'], [null, 12, 22], ['n/a', 13, 23]]), null, 8);
  assert.deepEqual(series.map((s) => [s.name, s.color, s.points]), [
    ['a', 0, [[1, 10]]],
    ['b', 1, [[1, 20], [2, 21.5]]],
  ]);
  assert.equal(points, 3);
  assert.equal(scatterSeries(data(['x', 'a'], [[null, 1]]), null, 8).points, 0);
});

test('a colour column splits the points by category, in name order', () => {
  const rows: CellValue[][] = [[1, 10, 'South'], [2, 11, 'North'], [3, 12, 'South'], [4, 13, null]];
  const { series } = scatterSeries(data(['x', 'a', 'region'], rows), 2, 8);
  assert.deepEqual(series.map((s) => [s.name, s.color, s.points.length]), [['(empty)', 0, 1], ['North', 1, 1], ['South', 2, 2]]);

  const two = scatterSeries(data(['x', 'a', 'b', 'region'], [[1, 10, 20, 'North'], [2, 11, 21, 'South']]), 3, 8).series;
  assert.deepEqual(two.map((s) => [s.name, s.color, s.value]), [['North · a', 0, 0], ['North · b', 0, 1], ['South · a', 1, 0], ['South · b', 1, 1]]);
});

test('categories beyond the palette share "Other", keeping the most common ones', () => {
  const rows: CellValue[][] = ['d', 'a', 'b', 'b', 'c', 'c', 'd', 'e'].map((c, i) => [i, i, c]);
  const { series, points } = scatterSeries(data(['x', 'y', 'region'], rows), 2, 4);
  assert.deepEqual(series.map((s) => [s.name, s.other, s.points.length]), [['b', false, 2], ['c', false, 2], ['d', false, 2], ['Other', true, 2]]);
  assert.equal(points, rows.length);
});

test('pie tooltip escapes the slice name from the database', () => {
  const html = pieTooltipHtml({ name: '<img src=x onerror=alert(1)>', value: 1234, percent: 12.5, marker: '<span>•</span>' }, String);
  assert.ok(!html.includes('<img'));
  assert.ok(html.includes('&lt;img src=x onerror=alert(1)&gt;'));
  assert.ok(html.startsWith('<span>•</span>'));
  assert.ok(html.includes('<b>1234</b> · 12.5%'));
  assert.equal(escapeHtml(`a&b"c'd`), 'a&amp;b&quot;c&#39;d');
});

test('a box per row: five numbers after the axis, or none for a group without values', () => {
  assert.deepEqual(boxStats([['North', 1, '2.5', 3, 4, 5], ['South', null, null, null, null, null], [null, 0, 0, 0, 0, 0]]), [[1, 2.5, 3, 4, 5], null, [0, 0, 0, 0, 0]]);
});

test('box tooltip lists the numbers from the top down and escapes the group name', () => {
  assert.equal(
    boxTooltipHtml('<b>x</b>', [1, 2, 3, 4, 5], String),
    '&lt;b&gt;x&lt;/b&gt;<br/>Maximum: <b>5</b><br/>Upper quartile: <b>4</b><br/>Median: <b>3</b><br/>Lower quartile: <b>2</b><br/>Minimum: <b>1</b>'
  );
  assert.ok(boxTooltipHtml('', [1, 2, 3, 4, 5], String).startsWith('(empty)<br/>'));
});
