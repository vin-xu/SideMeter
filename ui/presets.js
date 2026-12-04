'use strict';
const deviceKeys=Object.keys(deviceNames);
const modeLabels={basic:'简洁',normal:'普通',pro:'专业版',advanced:'全量'};
const sizes=[85,100];
const densities={compact:'紧凑',standard:'标准',roomy:'宽松'};
const surfaceFields={
  cpu:[['利用率','cpuLoad'],['温度','cpuTemp'],['风扇转速','cpuFan'],...summary.cpu],
  gpu:[['利用率','gpuLoad'],['温度','gpuTemp'],['风扇转速','gpuFan'],...summary.gpu],
  ram:[['已用容量','ramPair'],['容量条与占用率','ramPercent'],['可用容量','ramFree'],['内存速率','ramSpeed']],
  disk:[['读写总速率','diskThroughput'],['读取速度','diskRead'],['写入速度','diskWrite'],['温度','diskTemp'],['可用空间','diskFree'],['活动时间','active'],['健康度','diskHealth']],
  net:[['下载速度','rx'],['上传速度','tx'],['网卡与链路速率','networkLine']]
};
const extraFields={};
const fieldChoices={};
for(const key of deviceKeys) {
  const surfaceIds=surfaceFields[key].map(([,id])=>id);
  extraFields[key]=advanced[key][1].filter(([,id])=>!surfaceIds.includes(id));
  if(key==='ram') extraFields.ram=extraFields.ram.filter(([,id])=>id!=='ramUsed');
  if(key==='cpu') extraFields.cpu.unshift(['最忙逻辑处理器','busyCore']);
  if(key==='disk') {
    const extraDiskIds=['firmware','diskBus','diskVolumeUsed','diskOther','diskUnallocated','diskLinkMax'];
    extraFields.disk.push(...diskFacts.filter(([,id])=>extraDiskIds.includes(id)),...transfers);
  }
  fieldChoices[key]=[...surfaceFields[key],...extraFields[key]];
}
const allFieldIds=Object.values(fieldChoices).flat().map(([,id])=>id);
const compactFields={
  cpu:['cpuLoad','cpuTemp','cpuFan'],gpu:['gpuLoad','gpuTemp','gpuFan'],
  ram:['ramPair','ramPercent'],disk:['diskThroughput','diskTemp'],net:['rx','tx']
};
const dailyFields=[
  ...compactFields.cpu,'cpuMHz','cpuPower',...compactFields.gpu,'gpuClock','gpuPower','vramPair',
  ...compactFields.ram,'ramFree','diskRead','diskWrite','diskTemp','diskFree','active',...compactFields.net,'networkLine'
];
const presetFields={
  basic:Object.values(compactFields).flat(),
  normal:dailyFields,
  advanced:allFieldIds
};
// Published from the saved “我的默认” layout. Keep only presentation settings.
const professionalPreset={
  order:['cpu','gpu','ram','disk','net'],hidden:[],
  omit:['disk','formatPair','diskPair','systemPage','firmware','diskBus','diskVolumeUsed','diskOther','diskUnallocated',
    'installedRam','formFactor','ramModified','standby','ramFreeZero','slots','ramReserved','nonpaged','paged',
    'diskId','mediaLink','diskLinkMax','networkBits','logicalCount','cpuNominal','busyCore','writeQueue',
    'active','diskThroughput','readQueue','diskActivity','latency','nicModel','network','nicType','ipv6','hotspot',
    'memTemp','driverVersion','driverDate','pci','directX','gpuReserved','memClock','gpuFan','idle',...cpuSystemFields.map(([,id])=>id)],
  space:{},
  type:{},scale:100,density:'standard',charts:true
};
function detailed(mode) {return mode==='advanced' || (mode==='pro' && preferences.presentation==='advanced');}
function shown(id) {return !preferences.omit.includes(id);}
function defaults(mode) {
  if(mode==='pro') return normalizePreferences('normal',professionalPreset);
  return {order:[...deviceKeys],hidden:[],omit:allFieldIds.filter(id=>!presetFields[mode].includes(id)),
    space:{},type:{},scale:100,density:'standard',charts:mode!=='basic'};
}
function validList(value,allowed) {
  return Array.isArray(value)?[...new Set(value.filter(item=>allowed.includes(item)))]:[];
}
function normalizePreferences(mode,saved) {
  const p=defaults(mode);
  if(!saved || typeof saved!=='object') return p;
  p.order=[...new Set([...validList(saved.order,deviceKeys),...deviceKeys])];
  p.hidden=validList(saved.hidden,deviceKeys);
  if(p.hidden.length===deviceKeys.length) p.hidden=p.hidden.filter(key=>key!==p.order[0]);
  if(Array.isArray(saved.omit)) p.omit=validList(saved.omit,allFieldIds);
  p.type=readType(saved.type);
  if(saved.space) p.space={};
  for(const key of deviceKeys) {
    const value=saved.space?.[key];
    if(Number.isFinite(value) && value>=0 && value<=10) p.space[key]=value;
  }
  if(sizes.includes(saved.scale)) p.scale=saved.scale;
  if(Object.hasOwn(densities,saved.density)) p.density=saved.density;
  if(typeof saved.charts==='boolean') p.charts=saved.charts;
  if(mode==='pro' && saved.presentation==='advanced') p.presentation='advanced';
  return p;
}
// Version 1 stored only overrides. Some readings were always visible in that UI.
function legacyPreferences(mode,saved) {
  const p=normalizePreferences(mode,saved);
  if(mode==='basic') {p.omit=defaults('basic').omit;p.charts=false;return p;}
  const hidden=new Set(Array.isArray(saved.omit)?saved.omit:['cpuVoltage','gpuVoltage','memClock']);
  const visible=new Set([...dailyFields,'ramSpeed','diskHealth']);
  visible.delete('active');
  for(const [,id] of [...summary.cpu,...summary.gpu]) {
    if(mode==='advanced' || !hidden.has(id)) visible.add(id);
    else visible.delete(id);
  }
  if(mode==='advanced'){
    for(const [,id] of [...Object.values(advanced).flatMap(([,entries])=>entries),...transfers]) {
      if(!hidden.has(id)) visible.add(id);
    }
  }
  p.omit=allFieldIds.filter(id=>!visible.has(id));
  return p;
}
