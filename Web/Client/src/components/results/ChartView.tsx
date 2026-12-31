// Renders a chart node's results (Bar / Line / Area / Scatter / Box / Pie) with Apache ECharts.
//
// The Engine returns the chart's horizontal axis as the first column and each data series
// as a following column (a scatter chart's colour column comes last; a box plot has its minimum,
// quartiles and maximum instead). The results table is always shown alongside, so the chart never
// carries the data alone (it is also the accessible table view).
//
// Styling follows the dataviz guidance used for this app: validated categorical palette in
// fixed order, thin marks (2px lines, 4px rounded bar ends on the baseline side, 2px surface
// gaps), recessive grid/axes, a legend only for 2+ series, and hover tooltips everywhere.
import { useEffect, useMemo, useRef } from 'react';
import * as echarts from 'echarts/core';
import { BarChart, BoxplotChart, LineChart, PieChart, ScatterChart } from 'echarts/charts';
import { DataZoomComponent, GridComponent, LegendComponent, TooltipComponent } from 'echarts/components';
import { CanvasRenderer } from 'echarts/renderers';
import type { EChartsCoreOption } from 'echarts/core';
import type { ChartSpec } from '../../lib/graph';
import { boxStats, boxTooltipHtml, pieTooltipHtml, scatterSeries, toNumber } from '../../lib/chartData';
import type { GridData } from './ResultsGrid';
import { formatCell, formatNumber } from '../../lib/util';

echarts.use([BarChart, BoxplotChart, LineChart, PieChart, ScatterChart, GridComponent, TooltipComponent, LegendComponent, DataZoomComponent, CanvasRenderer]);

// Validated categorical palette (dataviz reference instance, light mode), fixed order.
const SERIES_COLORS = ['#257de0', '#f47230', '#00b894', '#f2a600', '#ee7fac', '#008a17', '#6a4ce2', '#ec4647'];
const OTHER_COLOR = '#8b93a7';
const INK = { text: '#1a2233', text2: '#4b5468', text3: '#667085', grid: '#eef0f5', axis: '#cdd3e0', surface: '#ffffff' };
const FONT = 'Inter, -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif';

/** More categories than this get a scrollable window instead of cramming every bar in. */
const MAX_VISIBLE_CATEGORIES = 24;
/** More scatter points than this are drawn smaller and see-through, so dense areas show. */
const MAX_SOLID_POINTS = 300;
/** A second cue beside colour for telling scatter series apart. */
const POINT_SHAPES = ['circle', 'triangle', 'diamond', 'rect'];

const compact = new Intl.NumberFormat(undefined, { notation: 'compact', maximumFractionDigits: 1 });

function truncate(s: string, n: number) {
  return s.length > n ? s.slice(0, n - 1) + '…' : s;
}

const tooltipBase = {
  backgroundColor: INK.surface,
  borderColor: '#e4e7ee',
  borderWidth: 1,
  padding: [8, 12],
  textStyle: { color: INK.text, fontFamily: FONT, fontSize: 12.5 },
  extraCssText: 'border-radius:8px;box-shadow:0 4px 12px rgba(16,24,40,.08);',
};

const legendBase = { top: 4, left: 0, itemWidth: 12, itemHeight: 8, itemGap: 16, textStyle: { color: INK.text2, fontSize: 12 } };

/** Tick labels for a numeric axis that needn't start at zero: compact only while ticks stay distinct (not years or ids). */
function tickFormatter(values: number[]): (v: number) => string {
  const min = values.reduce((a, b) => Math.min(a, b), Infinity);
  const max = values.reduce((a, b) => Math.max(a, b), -Infinity);
  const size = Math.max(Math.abs(min), Math.abs(max));
  if (size < 10_000) return String;
  return max - min < size / 5 ? formatNumber : (v) => compact.format(v);
}

const isCrowded = (categories: string[]) => categories.length > MAX_VISIBLE_CATEGORIES;

function categoryAxis(categories: string[], boundaryGap: boolean) {
  const longLabels = categories.some((c) => c.length > 10);
  return {
    type: 'category',
    data: categories,
    boundaryGap,
    axisLine: { lineStyle: { color: INK.axis } },
    axisTick: { show: false },
    axisLabel: {
      color: INK.text2,
      fontSize: 11.5,
      hideOverlap: true,
      rotate: longLabels && !isCrowded(categories) ? 30 : 0,
      formatter: (v: string) => truncate(v, 16),
    },
  };
}

/** Scrolls through the categories when there are too many to show at once. */
function categoryZoom(categories: string[]) {
  if (!isCrowded(categories)) return undefined;
  return [
    { type: 'inside', startValue: 0, endValue: MAX_VISIBLE_CATEGORIES - 1, zoomOnMouseWheel: false, moveOnMouseWheel: true },
    {
      type: 'slider',
      height: 18,
      bottom: 8,
      startValue: 0,
      endValue: MAX_VISIBLE_CATEGORIES - 1,
      borderColor: 'transparent',
      backgroundColor: '#f2f4f8',
      fillerColor: 'rgba(79,70,229,.12)',
      handleStyle: { color: '#fff', borderColor: INK.axis },
      moveHandleSize: 0,
      showDetail: false,
      brushSelect: false,
    },
  ];
}

function buildScatterOption(data: GridData, colorColumn: number | null): BuiltChart {
  // A saved colour column that no longer reaches the chart isn't in the results.
  const color = colorColumn != null && colorColumn === data.columns.length - 1 ? colorColumn : null;
  const axis = data.columns[0];
  const names = data.columns.slice(1, color ?? undefined).slice(0, SERIES_COLORS.length);
  if (!axis || names.length === 0 || data.rows.length === 0) return null;

  const { series, points } = scatterSeries(data, color, SERIES_COLORS.length);
  if (points === 0) return { empty: `No row has a number in both ${axis} and a value column.` };

  const dense = points > MAX_SOLID_POINTS;
  const legend = series.length >= 2 || color != null;
  const yName = names.length === 1 ? names[0] : undefined;
  const axisStyle = (name: string | undefined, values: number[]) => ({
    type: 'value',
    scale: true,
    name,
    nameLocation: 'middle',
    nameTextStyle: { color: INK.text2, fontSize: 12 },
    splitLine: { lineStyle: { color: INK.grid } },
    axisLabel: { color: INK.text3, fontSize: 11.5, hideOverlap: true, formatter: tickFormatter(values) },
  });
  const all = series.flatMap((s) => s.points);

  return {
    label: `Scatter chart of ${names.join(', ')} against ${axis}${color != null ? `, coloured by ${data.columns[color]}` : ''} (${points} points)`,
    option: {
      textStyle: { fontFamily: FONT },
      animationDuration: 450,
      grid: { left: 8, right: 16, top: legend ? 40 : 16, bottom: 8, outerBoundsMode: 'same', outerBoundsContain: 'all' },
      legend: legend ? { ...legendBase, type: 'scroll', right: 0, itemHeight: 10 } : undefined,
      tooltip: {
        ...tooltipBase,
        trigger: 'item',
        formatter: (p: { seriesIndex: number; value: [number, number]; marker: string }) => {
          const s = series[p.seriesIndex];
          const esc = echarts.format.encodeHTML;
          const head = color != null ? `${p.marker}${esc(s.category ?? '')}<br/>` : p.marker;
          return `${head}${esc(names[s.value])}: <b>${formatNumber(p.value[1])}</b><br/>${esc(axis)}: <b>${formatNumber(p.value[0])}</b>`;
        },
      },
      xAxis: { ...axisStyle(axis, all.map((p) => p[0])), nameGap: 26, axisLine: { show: true, onZero: false, lineStyle: { color: INK.axis } }, axisTick: { show: false } },
      yAxis: { ...axisStyle(yName, all.map((p) => p[1])), nameGap: 44, axisLine: { show: false }, axisTick: { show: false } },
      series: series.map((s) => ({
        name: s.name,
        type: 'scatter',
        data: s.points,
        // Colour is the category (or the value column when there is none); the shape tells
        // value columns apart, or backs up the colour when there is only one.
        symbol: POINT_SHAPES[(names.length > 1 ? s.value : s.color) % POINT_SHAPES.length],
        symbolSize: dense ? 7 : 10,
        itemStyle: {
          color: s.other ? OTHER_COLOR : SERIES_COLORS[s.color],
          opacity: dense ? 0.55 : 0.9,
          borderColor: INK.surface,
          borderWidth: dense ? 0.5 : 1,
        },
        emphasis: { focus: legend ? 'series' : 'none', scale: 1.4 },
      })),
    },
  };
}

function buildBoxOption(data: GridData): BuiltChart {
  const [axis, first] = data.columns;
  if (!axis || data.columns.length < 6 || data.rows.length === 0) return null;

  // "Minimum total_amount" -> "total_amount"
  const value = first.replace(/^Minimum /, '');
  const categories = data.rows.map((r) => formatCell(r[0], data.columnTypes[0]));
  const boxes = boxStats(data.rows);
  const drawn = boxes.flatMap((b) => b ?? []);
  if (drawn.length === 0) return { empty: `No group has a number in ${value}.` };

  return {
    label: `Box plot of ${value} by ${axis} (${categories.length} ${categories.length === 1 ? 'group' : 'groups'})`,
    option: {
      textStyle: { fontFamily: FONT },
      animationDuration: 450,
      grid: { left: 8, right: 16, top: 16, bottom: isCrowded(categories) ? 52 : 8, outerBoundsMode: 'same', outerBoundsContain: 'all' },
      tooltip: {
        ...tooltipBase,
        // Anywhere above a group, not just on its thin box.
        trigger: 'axis',
        axisPointer: { type: 'shadow', shadowStyle: { color: 'rgba(79,70,229,.06)' } },
        formatter: (p: { dataIndex: number }[]) => {
          const box = p.length > 0 ? boxes[p[0].dataIndex] : null;
          return box ? boxTooltipHtml(categories[p[0].dataIndex], box, formatNumber) : '';
        },
      },
      xAxis: categoryAxis(categories, true),
      yAxis: {
        type: 'value',
        // Boxes show a spread, not a size: they needn't start at zero.
        scale: true,
        name: value,
        nameLocation: 'middle',
        nameGap: 44,
        nameTextStyle: { color: INK.text2, fontSize: 12 },
        splitLine: { lineStyle: { color: INK.grid } },
        axisLabel: { color: INK.text3, fontSize: 11.5, formatter: tickFormatter(drawn) },
      },
      dataZoom: categoryZoom(categories),
      series: [
        {
          name: value,
          type: 'boxplot',
          // A group without values keeps its place on the axis, with no box ('-' is ECharts' missing value).
          data: boxes.map((b) => b ?? ['-', '-', '-', '-', '-']),
          boxWidth: [8, 48],
          itemStyle: { color: 'rgba(37,125,224,.18)', borderColor: SERIES_COLORS[0], borderWidth: 2 },
          emphasis: { itemStyle: { color: 'rgba(37,125,224,.32)', borderColor: SERIES_COLORS[0], borderWidth: 2, shadowColor: 'transparent' } },
        },
      ],
    },
  };
}

/** Null: nothing to plot until the chart has rows and columns. */
type BuiltChart = { option: EChartsCoreOption; label: string } | { empty: string } | null;

function buildChartOption({ type, stacked, colorColumn }: ChartSpec, data: GridData): BuiltChart {
  if (type === 'Scatter Chart') return buildScatterOption(data, colorColumn);
  if (type === 'Box Plot') return buildBoxOption(data);
  const [axis, ...allSeries] = data.columns;
  const series = allSeries.slice(0, SERIES_COLORS.length);
  if (!axis || series.length === 0 || data.rows.length === 0) return null;

  const categories = data.rows.map((r) => formatCell(r[0], data.columnTypes[0]));
  const values = series.map((_, i) => data.rows.map((r) => toNumber(r[i + 1])));
  const multi = series.length >= 2;

  if (type === 'Pie Chart') {
    const sorted = categories
      .map((name, i) => ({ name, value: values[0][i] ?? 0 }))
      .filter((d) => d.value > 0)
      .sort((a, b) => b.value - a.value);
    // Never more slices than categorical hues: the tail folds into "Other".
    const slices =
      sorted.length > SERIES_COLORS.length
        ? [
            ...sorted.slice(0, SERIES_COLORS.length - 1),
            { name: 'Other', value: sorted.slice(SERIES_COLORS.length - 1).reduce((n, d) => n + d.value, 0), other: true },
          ]
        : sorted;
    const total = slices.reduce((n, d) => n + d.value, 0);
    return {
      label: `Pie chart of ${series[0]} by ${axis} (${slices.length} slices)`,
      option: {
        textStyle: { fontFamily: FONT },
        tooltip: {
          ...tooltipBase,
          trigger: 'item',
          valueFormatter: (v: unknown) => formatNumber(Number(v)),
          formatter: (p: { name: string; value: number; percent: number; marker: string }) => pieTooltipHtml(p, formatNumber),
        },
        // Legend sits beside the ring (not pinned to the far edge of a wide card).
        legend: { type: 'scroll', orient: 'vertical', left: '58%', top: 'middle', icon: 'circle', itemWidth: 9, itemHeight: 9, textStyle: { color: INK.text2, fontSize: 12 } },
        series: [
          {
            type: 'pie',
            radius: ['46%', '74%'],
            center: ['36%', '50%'],
            padAngle: 1,
            itemStyle: { borderColor: INK.surface, borderWidth: 2, borderRadius: 4 },
            label: {
              show: true,
              position: 'center',
              formatter: () => `{v|${compact.format(total)}}\n{l|${truncate(series[0], 22)}}`,
              rich: { v: { fontSize: 22, fontWeight: 700, color: INK.text, lineHeight: 28 }, l: { fontSize: 12, color: INK.text3 } },
            },
            emphasis: { scale: true, scaleSize: 5, label: { show: true } },
            labelLine: { show: false },
            data: slices.map((d, i) => ({
              name: d.name,
              value: d.value,
              itemStyle: { color: 'other' in d ? OTHER_COLOR : SERIES_COLORS[i] },
            })),
          },
        ],
      },
    };
  }

  const isArea = type === 'Area Chart';
  const isLine = type === 'Line Chart' || isArea;
  const stack = isArea && stacked && multi;
  const kind = stack ? 'Stacked area' : isArea ? 'Area' : isLine ? 'Line' : 'Bar';

  return {
    label: `${kind} chart of ${series.join(', ')} by ${axis} (${categories.length} ${isLine ? 'points' : 'categories'})`,
    option: {
      color: SERIES_COLORS,
      textStyle: { fontFamily: FONT },
      animationDuration: 450,
      grid: { left: 8, right: 16, top: multi ? 40 : 16, bottom: isCrowded(categories) ? 52 : 8, containLabel: true },
      legend: multi
        ? { ...legendBase, icon: 'roundRect' }
        : undefined,
      tooltip: {
        ...tooltipBase,
        trigger: 'axis',
        axisPointer: isLine
          ? { type: 'line', lineStyle: { color: INK.axis, width: 1 } }
          : { type: 'shadow', shadowStyle: { color: 'rgba(79,70,229,.06)' } },
        valueFormatter: (v: unknown) => (v == null ? '—' : formatNumber(Number(v))),
      },
      xAxis: categoryAxis(categories, !isLine),
      yAxis: {
        type: 'value',
        splitLine: { lineStyle: { color: INK.grid } },
        axisLabel: { color: INK.text3, fontSize: 11.5, formatter: (v: number) => compact.format(v) },
      },
      dataZoom: categoryZoom(categories),
      series: series.map((name, i) =>
        isLine
          ? {
              name,
              type: 'line',
              data: values[i],
              stack: stack ? 'total' : undefined,
              // Smoothed edges of stacked areas would cross where a band is thin.
              smooth: stack ? 0 : 0.25,
              symbol: 'circle',
              symbolSize: 8,
              showSymbol: categories.length <= 40,
              lineStyle: { width: 2 },
              itemStyle: { borderColor: INK.surface, borderWidth: 2 },
              emphasis: { focus: multi ? 'series' : 'none', scale: 1.4 },
              // A soft area under a single series; several series stay as lines (no stacking implied).
              // An area chart fills every series: see-through when they overlap, stronger when stacked.
              areaStyle: isArea
                ? { opacity: stack ? 0.5 : multi ? 0.18 : 0.3 }
                : multi
                ? undefined
                : {
                    color: new echarts.graphic.LinearGradient(0, 0, 0, 1, [
                      { offset: 0, color: 'rgba(37,125,224,.22)' },
                      { offset: 1, color: 'rgba(37,125,224,0)' },
                    ]),
                  },
            }
          : {
              name,
              type: 'bar',
              data: values[i],
              barMaxWidth: 36,
              barGap: '8%',
              // 4px rounded data end, square on the baseline (negative bars round downwards).
              itemStyle: {
                borderRadius: (params: { value: number | null }) => ((params.value ?? 0) < 0 ? [0, 0, 4, 4] : [4, 4, 0, 0]),
              },
              emphasis: { focus: multi ? 'series' : 'none' },
            }
      ),
    },
  };
}

export default function ChartView({ type, stacked, colorColumn, data }: ChartSpec & { data: GridData }) {
  const ref = useRef<HTMLDivElement>(null);
  const chartRef = useRef<echarts.ECharts | null>(null);
  const result = useMemo(() => buildChartOption({ type, stacked, colorColumn }, data), [type, stacked, colorColumn, data]);
  const built = result && 'option' in result ? result : null;

  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    const chart = echarts.init(el, undefined, { renderer: 'canvas' });
    chartRef.current = chart;
    const ro = new ResizeObserver(() => chart.resize());
    ro.observe(el);
    return () => {
      ro.disconnect();
      chart.dispose();
      chartRef.current = null;
    };
  }, []);

  useEffect(() => {
    if (!chartRef.current || !built) return;
    const reduceMotion = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
    chartRef.current.setOption({ ...built.option, animation: !reduceMotion }, { notMerge: true });
  }, [built]);

  // The container is always mounted (ECharts initialises on it once); it's hidden while
  // there is nothing to plot.
  return (
    <>
      {!built && (
        <p className="muted" style={{ padding: '24px 0' }}>
          {result && 'empty' in result ? result.empty : data.rows.length === 0 ? 'No rows to chart.' : 'Choose a horizontal axis and at least one value to plot.'}
        </p>
      )}
      <div ref={ref} className="chart-wrap" role="img" aria-label={built?.label} hidden={!built} />
    </>
  );
}
