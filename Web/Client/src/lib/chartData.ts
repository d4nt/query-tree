// Results rows -> plottable data for ChartView (pure, so it is unit-tested without ECharts).
import type { CellValue } from './types';
// '.ts' so the node:test unit tests (type stripping, no bundler) can load it too.
import { formatCell } from './util.ts';

export function toNumber(v: unknown): number | null {
  if (typeof v === 'number') return v;
  if (typeof v === 'string' && v.trim() !== '' && !isNaN(Number(v))) return Number(v);
  return null;
}

/** Escapes text from a database before it goes into tooltip HTML (ECharts renders formatter output as HTML). */
export function escapeHtml(s: string): string {
  return s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&#39;');
}

/** Tooltip HTML for a pie slice; `marker` is ECharts' own (trusted) colour dot, `name` comes from the database. */
export function pieTooltipHtml(p: { name: string; value: number; percent: number; marker: string }, formatValue: (n: number) => string): string {
  return `${p.marker}${escapeHtml(String(p.name))}<br/><b>${formatValue(p.value)}</b> · ${p.percent}%`;
}

export interface ScatterSeries {
  /** Legend text. */
  name: string;
  /** Which value column (0 = the first after the axis). */
  value: number;
  /** Colour group of the points, when the chart has a colour column. */
  category?: string;
  /** Position in the categorical palette. */
  color: number;
  /** The group that collects the categories left without a colour of their own. */
  other: boolean;
  points: [number, number][];
}

const compareText = (a: string, b: string) => a.localeCompare(b, undefined, { numeric: true, sensitivity: 'base' });

/**
 * Splits scatter results (axis, value columns…, optional colour column last) into one series
 * per value column and colour category. Rows without a number on both axes have no place on
 * the chart and are left out. Never more than `maxColors` colours: with more categories the
 * most common keep one, and the rest share "Other".
 */
export function scatterSeries(
  data: { columns: string[]; columnTypes: string[]; rows: CellValue[][] },
  colorColumn: number | null,
  maxColors: number
): { series: ScatterSeries[]; points: number } {
  const names = data.columns.slice(1, colorColumn ?? undefined).slice(0, maxColors);
  const pointsOf = (rows: CellValue[][], value: number) =>
    rows.flatMap((r): [number, number][] => {
      const x = toNumber(r[0]);
      const y = toNumber(r[value + 1]);
      return x == null || y == null ? [] : [[x, y]];
    });

  const series: ScatterSeries[] = [];
  if (colorColumn == null) {
    names.forEach((name, value) => series.push({ name, value, color: value, other: false, points: pointsOf(data.rows, value) }));
  } else {
    const groups = new Map<string, CellValue[][]>();
    for (const r of data.rows) {
      const category = formatCell(r[colorColumn], data.columnTypes[colorColumn]) || '(empty)';
      const rows = groups.get(category);
      if (rows) rows.push(r);
      else groups.set(category, [r]);
    }
    const byCount = [...groups.entries()].sort((a, b) => b[1].length - a[1].length || compareText(a[0], b[0]));
    const kept = byCount.length > maxColors ? byCount.slice(0, maxColors - 1) : byCount;
    const rest = byCount.slice(kept.length).flatMap(([, rows]) => rows);
    // Listed (and coloured) by name, so colours don't follow the counts.
    const listed = kept.sort((a, b) => compareText(a[0], b[0])).map(([category, rows]) => ({ category, rows, other: false }));
    if (rest.length) listed.push({ category: 'Other', rows: rest, other: true });
    listed.forEach(({ category, rows, other }, color) =>
      names.forEach((name, value) =>
        series.push({ name: names.length > 1 ? `${category} · ${name}` : category, value, category, color, other, points: pointsOf(rows, value) })
      )
    );
  }
  const plotted = series.filter((s) => s.points.length > 0);
  return { series: plotted, points: plotted.reduce((n, s) => n + s.points.length, 0) };
}

/** Minimum, lower quartile, median, upper quartile, maximum: the order both the Engine and ECharts use. */
export type BoxStats = [number, number, number, number, number];

/** The box of each box plot row (axis, then the five numbers), or null for a group without values. */
export function boxStats(rows: CellValue[][]): (BoxStats | null)[] {
  return rows.map((r) => {
    const stats = [1, 2, 3, 4, 5].map((i) => toNumber(r[i]));
    return stats.some((v) => v == null) ? null : (stats as BoxStats);
  });
}

/** Tooltip HTML for one box: largest number first, as they are drawn. */
export function boxTooltipHtml(category: string, stats: BoxStats, formatValue: (n: number) => string): string {
  const [min, q1, median, q3, max] = stats.map(formatValue);
  const lines = [['Maximum', max], ['Upper quartile', q3], ['Median', median], ['Lower quartile', q1], ['Minimum', min]];
  return [escapeHtml(category || '(empty)'), ...lines.map(([label, v]) => `${label}: <b>${v}</b>`)].join('<br/>');
}
