const fs = require('fs');
const path = require('path');
const echarts = require('./assets/echarts.min.js');

const groups = [
  {
    name: 'Core candidates',
    color: '#2A9D8F',
    data: [
      { name: 'Endless inventory\n& Forge browser', value: [1, 5], label: { position: 'right' } },
      { name: 'Endless run report\n& Forge analytics', value: [2, 5], label: { position: 'right' } },
      { name: 'Opt-in team\nsynergy panel', value: [2, 4], label: { position: 'right' } },
      { name: 'Endless combat\nmath previews', value: [2, 3], label: { position: 'right' } }
    ]
  },
  {
    name: 'Experimental / optional',
    color: '#E9A23B',
    data: [
      { name: 'Loop modifiers\n& Forge challenges', value: [4, 5], label: { position: 'left' } },
      { name: 'Co-op card, relic\n& gold trading', value: [4, 4], label: { position: 'left' } },
      { name: 'Accessibility\nmap options', value: [1, 3], label: { position: 'right' } },
      { name: 'Local animation\nspeed controls', value: [2, 2], label: { position: 'right' } }
    ]
  },
  {
    name: 'Keep separate / defer',
    color: '#D65F5F',
    data: [
      { name: 'Multiplayer\nsave slots', value: [5, 3], label: { position: 'left' } },
      { name: 'Mid-combat\nteammate revival', value: [4, 2], label: { position: 'left' } }
    ]
  }
];

const option = {
  animation: false,
  backgroundColor: '#F7F5F0',
  title: {
    text: 'Unlimited Gameplay: Feature Fit vs Multiplayer Risk',
    subtext: 'Editorial scores, not community votes • Higher fit and lower risk are preferable',
    left: 34,
    top: 22,
    textStyle: { color: '#252A34', fontSize: 25, fontWeight: 700 },
    subtextStyle: { color: '#69707D', fontSize: 14 }
  },
  legend: {
    top: 92,
    left: 36,
    itemWidth: 15,
    itemHeight: 15,
    textStyle: { color: '#3E4652', fontSize: 13 }
  },
  grid: { left: 85, right: 185, top: 145, bottom: 82 },
  xAxis: {
    name: 'Multiplayer implementation risk (1 = low, 5 = very high)',
    nameLocation: 'middle',
    nameGap: 47,
    min: 0.5,
    max: 5.5,
    interval: 1,
    axisLabel: { color: '#4B5360', fontSize: 13 },
    nameTextStyle: { color: '#343B46', fontSize: 14, fontWeight: 600 },
    splitLine: { lineStyle: { color: '#DDD9D0', type: 'dashed' } },
    axisLine: { lineStyle: { color: '#9AA1AA' } }
  },
  yAxis: {
    name: 'Fit and likely value for long modded runs (1–5)',
    nameLocation: 'middle',
    nameGap: 52,
    min: 0.5,
    max: 5.5,
    interval: 1,
    axisLabel: { color: '#4B5360', fontSize: 13 },
    nameTextStyle: { color: '#343B46', fontSize: 14, fontWeight: 600 },
    splitLine: { lineStyle: { color: '#DDD9D0', type: 'dashed' } },
    axisLine: { lineStyle: { color: '#9AA1AA' } }
  },
  series: groups.map((group, groupIndex) => ({
    name: group.name,
    type: 'scatter',
    data: group.data,
    symbolSize: 25,
    itemStyle: { color: group.color, borderColor: '#FFFFFF', borderWidth: 2 },
    label: {
      show: true,
      formatter: '{b}',
      distance: 10,
      color: '#252A34',
      fontSize: 12,
      lineHeight: 16,
      fontWeight: 600
    },
    emphasis: { disabled: true },
    markArea: groupIndex === 0 ? {
      silent: true,
      itemStyle: { color: 'rgba(42,157,143,0.07)' },
      label: { show: true, text: 'BEST CORE TARGETS', color: '#46847C', fontSize: 12, fontWeight: 700, position: 'insideTopLeft', distance: 12 },
      data: [[{ coord: [0.5, 5.5] }, { coord: [2.5, 3.5] }]]
    } : undefined
  })),
  graphic: [{
    type: 'text',
    right: 34,
    bottom: 20,
    style: {
      text: 'Scores reflect evidence strength, Unlimited Gameplay fit, duplication, and synchronization exposure.',
      fill: '#747B85',
      fontSize: 12
    }
  }]
};

const chart = echarts.init(null, null, { renderer: 'svg', ssr: true, width: 1500, height: 930 });
chart.setOption(option);
const svg = chart.renderToSVGString();
const output = path.join(__dirname, 'assets', 'feature-fit-risk-matrix.svg');
fs.writeFileSync(output, svg, 'utf8');
chart.dispose();
console.log(output);
