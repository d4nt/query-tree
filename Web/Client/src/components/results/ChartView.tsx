// Renders a chart node's results (Bar / Line / Pie) with Apache ECharts.
//
// The Engine returns the chart's horizontal axis as the first column and each data series
// as a following column. The results table is always shown alongside, so the chart never
// carries the data alone (it is also the accessible table view).
//
// Styling follows the dataviz guidance used for this app: validated categorical palette in
// fixed order, thin marks (2px lines, 4px rounded bar ends on the baseline side, 2px surface
// gaps), recessive grid/axes, a legend only for 2+ series, and hover tooltips everywhere.
import { useEffect, useMemo, useRef } from 'react';
import * as echarts from 'echarts/core';
import { BarChart, LineChart, PieChart } from 'echarts/charts';
import { DataZoomComponent, GridComponent, LegendComponent, TooltipComponent } from 'echarts/components';
import { CanvasRenderer } from 'echarts/renderers';
import type { EChartsCoreOption } from 'echarts/core';
import type { NodeType } from '../../lib/types';
import type { GridData } from './ResultsGrid';
import { formatCell, formatNumber } from '../../lib/util';

echarts.use([BarChart, LineChart, PieChart, GridComponent, TooltipComponent, LegendComponent, DataZoomComponent, CanvasRenderer]);

// Validated categorical palette (dataviz reference instance, light mode), fixed order.
export const SERIES_COLORS = ['#257de0', '#f47230', '#00b894', '#f2a600', '#ee7fac', '#008a17', '#6a4ce2', '#ec4647'];
const OTHER_COLOR = '#8b93a7';
const INK = { text: '#1a2233', text2: '#4b5468', text3: '#667085', grid: '#eef0f5', axis: '#cdd3e0', surface: '#ffffff' };
const FONT = 'Inter, -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif';

/** More categories than this get a scrollable window instead of cramming every bar in. */
const MAX_VISIBLE_CATEGORIES = 24;

const compact = new Intl.NumberFormat(undefined, { notation: 'compact', maximumFractionDigits: 1 });

function toNumber(v: unknown): number | null {
  if (typeof v === 'number') return v;
  if (typeof v === 'string' && v.trim() !== '' && !isNaN(Number(v))) return Number(v);
  return null;
}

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

export function buildChartOption(type: NodeType, data: GridData): { option: EChartsCoreOption; label: string } | null {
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
          formatter: (p: { name: string; value: number; percent: number; marker: string }) =>
            `${p.marker}${p.name}<br/><b>${formatNumber(p.value)}</b> · ${p.percent}%`,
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

  const isLine = type === 'Line Chart';
  const crowded = categories.length > MAX_VISIBLE_CATEGORIES;
  const longLabels = categories.some((c) => c.length > 10);

  return {
    label: `${isLine ? 'Line' : 'Bar'} chart of ${series.join(', ')} by ${axis} (${categories.length} ${isLine ? 'points' : 'categories'})`,
    option: {
      color: SERIES_COLORS,
      textStyle: { fontFamily: FONT },
      animationDuration: 450,
      grid: { left: 8, right: 16, top: multi ? 40 : 16, bottom: crowded ? 52 : 8, containLabel: true },
      legend: multi
        ? { top: 4, left: 0, icon: 'roundRect', itemWidth: 12, itemHeight: 8, itemGap: 16, textStyle: { color: INK.text2, fontSize: 12 } }
        : undefined,
      tooltip: {
        ...tooltipBase,
        trigger: 'axis',
        axisPointer: isLine
          ? { type: 'line', lineStyle: { color: INK.axis, width: 1 } }
          : { type: 'shadow', shadowStyle: { color: 'rgba(79,70,229,.06)' } },
        valueFormatter: (v: unknown) => (v == null ? '—' : formatNumber(Number(v))),
      },
      xAxis: {
        type: 'category',
        data: categories,
        boundaryGap: !isLine,
        axisLine: { lineStyle: { color: INK.axis } },
        axisTick: { show: false },
        axisLabel: {
          color: INK.text2,
          fontSize: 11.5,
          hideOverlap: true,
          rotate: longLabels && !crowded ? 30 : 0,
          formatter: (v: string) => truncate(v, 16),
        },
      },
      yAxis: {
        type: 'value',
        splitLine: { lineStyle: { color: INK.grid } },
        axisLabel: { color: INK.text3, fontSize: 11.5, formatter: (v: number) => compact.format(v) },
      },
      dataZoom: crowded
        ? [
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
          ]
        : undefined,
      series: series.map((name, i) =>
        isLine
          ? {
              name,
              type: 'line',
              data: values[i],
              smooth: 0.25,
              symbol: 'circle',
              symbolSize: 8,
              showSymbol: categories.length <= 40,
              lineStyle: { width: 2 },
              itemStyle: { borderColor: INK.surface, borderWidth: 2 },
              emphasis: { focus: multi ? 'series' : 'none', scale: 1.4 },
              // A soft area under a single series; several series stay as lines (no stacking implied).
              areaStyle: multi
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

export default function ChartView({ type, data }: { type: NodeType; data: GridData }) {
  const ref = useRef<HTMLDivElement>(null);
  const chartRef = useRef<echarts.ECharts | null>(null);
  const built = useMemo(() => buildChartOption(type, data), [type, data]);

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
          {data.rows.length === 0 ? 'No rows to chart.' : 'Choose a horizontal axis and at least one value to plot.'}
        </p>
      )}
      <div ref={ref} className="chart-wrap" role="img" aria-label={built?.label} hidden={!built} />
    </>
  );
}
