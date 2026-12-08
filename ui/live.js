'use strict';
function formatMessage(template,...values) { return template.replace(/\{(\d+)\}/g,(_,i)=>String(values[i])); }
const strip = document.querySelector('.strip');
const panel=document.getElementById('panel'), viewportBox=document.getElementById('viewport');
const detail = document.querySelector('#drive-detail');
const bridge = window.chrome.webview;
const deviceNames = { cpu: ['chip','CPU'], gpu: ['card','GPU'], ram: ['memory','内存'], disk: ['drive','硬盘'], net: ['network','网络'] };
let activeMode, latest = {}, bindings = [], lastStamp, detailOpen = false;
const history = { cpu: [], gpu: [] };
const trendSpecs={
  gpu:[['3D','engine3D','percent'],['Copy','engineCopy','percent'],['编码','encode','percent'],['解码','decode','percent']],
  disk:[['活动','diskActive','percent'],['总吞吐','diskRate','auto']],
  net:[['接收','rx','auto'],['发送','tx','auto']]
};
const tracks=new Map();
let trendPaths=new Map();
function trackView(key){
  const specs=(trendSpecs[key]||[]).filter(([,id])=>id==='diskRate'?
    shown('diskThroughput') || (shown('diskRead') && shown('diskWrite')):shown(id==='diskActive'?'active':id));
  if(!specs.length) return '';
  return '<div class="trends">'+specs.map(([label,id,scale])=>
    '<div title="最近 60 秒"><span>'+label+'</span><svg viewBox="0 0 120 24" preserveAspectRatio="none" aria-hidden="true"><path data-trend="'+id+'"/></svg>'+
    (key==='gpu' && scale==='percent'?field(id):'')+'</div>').join('')+'</div>';
}
function drawTrends(sample,fresh){
  if(!sample.stamp) return;
  for(const [group,specs] of Object.entries(trendSpecs)) for(const [,id,scale] of specs){
    const source=group==='disk'?sample.chosenDisk:group==='net'?sample.network:sample.gpu;
    let track=tracks.get(id);
    if(!track || track.source!==source){track={source,points:[]};tracks.set(id,track);}
    const points=track.points;
    let value=sample[id];
    if(id==='diskRate') value=Number.isFinite(sample.diskRead) && Number.isFinite(sample.diskWrite)?sample.diskRead+sample.diskWrite:null;
    if(id==='diskActive') value=Number.isFinite(sample.idle)?100-sample.idle:null;
    if(fresh){
      if(points.length && sample.stamp<points[points.length-1][0]) points.length=0;
      points.push([sample.stamp,value]);
      while(points.length && (points.length>120 || sample.stamp-points[0][0]>60000)) points.shift();
    }
    const trace=trendPaths.get(id);
    if(!trace) continue;
    let max=100;
    if(scale==='auto'){
      max=.001;
      for(const [,v] of points) if(Number.isFinite(v) && v>max) max=v;
    }
    let path='',previous=0;
    if(max>0) for(const [time,v] of points){
      if(!Number.isFinite(v)){previous=0;continue;}
      const x=120-(sample.stamp-time)/500, y=23-22*Math.max(0,Math.min(1,v/max));
      path+=(previous && time-previous<10000?'L':'M')+x.toFixed(1)+','+y.toFixed(1);previous=time;
    }
    trace.setAttribute('d',path);
  }
}
const icon = name => '<svg class="icon" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true"><use href="/icons.svg#'+name+'"/></svg>';
const field = key => '<span data-field="'+key+'"></span>';
const item = (label,key) => '<span class="item"><span class="key">'+label+'</span><b class="val">'+field(key)+'</b></span>';
const diskButton = '<button class="more-disk" data-action="detail" aria-controls="drive-detail">硬盘详情</button>';
const rotor = key => '<span class="rotor" title="'+key.toUpperCase()+' 风扇转速">'+icon('fan')+field(key+'Fan')+'</span>';
const ramMeter='<span class="memory-usage" title="已用内存占系统可用总容量的比例"><span class="meter" aria-hidden="true"><span></span></span>'+field('ramPercent')+'</span>';
const rows = entries => entries.map(([label,key])=>'<div><dt>'+label+'</dt><dd>'+field(key)+'</dd></div>').join('');
const graph = key => '<svg class="spark" viewBox="0 0 120 32" preserveAspectRatio="none" aria-hidden="true"><defs><linearGradient id="'+key+'Fill" x2="0" y2="1"><stop stop-color="currentColor" stop-opacity=".28"/><stop offset="1" stop-color="currentColor" stop-opacity="0"/></linearGradient></defs><path class="area" fill="url(#'+key+'Fill)"/><path class="trace"/></svg>';
const summary = {
  cpu:[['当前频率','cpuMHz'],['封装功耗','cpuPower'],['核心电压','cpuVoltage']],
  gpu:[['核心频率','gpuClock'],['板卡功耗','gpuPower'],['核心电压','gpuVoltage'],['专用显存','vramPair'],['显存频率','memClock']]
};
const cpuSystemFields=[
  ['进程数','processCount'],['线程数','threadCount'],['句柄数','handleCount'],['运行时间','uptimeSeconds'],
  ['插槽','cpuSockets'],['内核','physicalCores'],['虚拟化','virtualizationEnabled'],
  ['L1 缓存','l1Cache'],['L2 缓存','l2Cache'],['L3 缓存','l3Cache']
];
const advanced = {
  cpu:['处理器详情',[['型号','cpu'],['基准速度','cpuNominal'],['逻辑处理器','logicalCount'],...cpuSystemFields]],
  gpu:['图形引擎与显存',[['型号','gpu'],['3D','engine3D'],['Copy','engineCopy'],['视频编码','encode'],['视频解码','decode'],['共享 GPU 内存','sharedPair'],['GPU 内存合计','gpuPair'],['驱动保留','gpuReserved'],['热点温度','hotspot'],['显存温度','memTemp'],['驱动版本','driverVersion'],['驱动日期','driverDate'],['DirectX / 最高级别','directX'],['PCI 位置','pci']]],
  ram:['内存分配',[['已安装','installedRam'],['使用中','ramUsed'],['其中已压缩','compressed'],['已提交 / 上限','commitPair'],['系统缓存','cache'],['分页池','paged'],['非分页池','nonpaged'],['硬件保留','ramReserved'],['已用插槽','slots'],['外形规格','formFactor'],['已修改','ramModified'],['待机','standby'],['空闲与清零','ramFreeZero']]],
  disk:['存储与队列',[['磁盘 / 卷','diskId'],['型号','disk'],['容量 / 已格式化','formatPair'],['已使用 / 容量','diskPair'],['系统盘 / 页面文件','systemPage'],['介质 / 当前连接','mediaLink'],['活动时间','active'],['平均响应','latency'],['空闲时间','idle'],['平均读取队列','readQueue'],['平均写入队列','writeQueue'],['各磁盘活动','diskActivity']]],
  net:['传输统计',[['60 秒接收峰值','rxPeak'],['60 秒发送峰值','txPeak'],['接口本轮接收','rxTotal'],['接口本轮写入','txTotal'],['接收 / 发送','networkBits'],['适配器','network'],['型号','nicModel'],['连接类型','nicType'],['IPv4','ipv4'],['IPv6','ipv6']]]
};
const transfers=[['60 秒读取峰值','diskReadPeak'],['60 秒写入峰值','diskWritePeak'],['磁盘本轮读取','diskReadTotal'],['磁盘本轮写入','diskWriteTotal']];
const diskFacts = [['型号','disk'],['固件','firmware'],['卷','volumes'],['总线','diskBus'],['健康度','diskHealth'],['温度','diskTemp'],
  ['总容量','diskTotal'],['卷内已用','diskVolumeUsed'],['卷内可用','diskFree'],['其他已分配','diskOther'],['未分配','diskUnallocated'],
  ['当前连接','diskLink'],['支持的连接','diskLinkMax'],['读取','diskRead'],['写入','diskWrite'],['空闲时间','idle'],['平均读取队列','readQueue'],['平均写入队列','writeQueue'],...transfers];
function sensorStrip(key) {
  return (shown(key+'Fan')?rotor(key):'')+
    (shown(key+'Temp')?'<span class="meta">'+field(key+'Temp')+'</span>':'');
}
function diagnostics(key,mode) {
  const candidates=mode==='basic'?fieldChoices[key].filter(([,id])=>!compactFields[key].includes(id)):extraFields[key];
  const entries=candidates.filter(([,id])=>shown(id));
  const stats=key==='disk'?transfers.filter(([,id])=>shown(id)):[];
  const chart=preferences.charts && (detailed(mode) || entries.length || mode==='basic') ?
    (key==='cpu' && shown('cpuLoad')?'<div class="cores"></div>':trackView(key)):'';
  const rowsInCharts=chart && key==='gpu'?['engine3D','engineCopy','encode','decode']:[];
  const facts=entries.filter(([,id])=>!rowsInCharts.includes(id) && !stats.some(([,stat])=>stat===id));
  if(!facts.length && !chart && !stats.length) return '';
  const label=mode==='basic'?'更多指标':advanced[key][0];
  return '<section class="diagnostics">'+(facts.length || chart?'<h3>'+label+'</h3>'+chart+(facts.length?'<dl>'+rows(facts)+'</dl>':''):'')+
    (stats.length?'<h3>传输统计</h3><dl>'+rows(stats)+'</dl>':'')+'</section>';
}
function moduleContent(key,mode) {
  const [symbol,title]=deviceNames[key];
  const heading=icon(symbol)+'<h2>'+title+'</h2>';
  const processor=key==='cpu' || key==='gpu';
  let body;
  if(mode==='basic') {
    const main={cpu:'cpuLoad',gpu:'gpuLoad',ram:'ramPair',disk:'diskThroughput',net:'rx'}[key];
    const display={ramPair:'ramUsed',rx:'down'}[main]||main;
    const descriptions={cpu:'CPU 利用率',gpu:'GPU 利用率',ram:'已用内存',disk:'读取与写入速率之和',net:'下载速度'};
    let tail='';
    if(processor) tail=sensorStrip(key);
    else if(key==='disk' && shown('diskTemp')) tail='<span>盘温</span>'+field('diskTemp');
    else if(key==='net' && shown('tx')) tail=field('up');
    else if(key==='ram' && shown('ramPercent')) tail=ramMeter;
    body='<div class="compact-heading">'+heading+'</div>'+
      (shown(main)?'<div class="compact-value" title="'+descriptions[key]+'"><strong>'+field(display)+'</strong></div>':'')+
      (tail?'<span class="secondary">'+tail+'</span>':'');
  } else if(processor) {
    const metrics=summary[key].filter(([,id])=>shown(id)).map(pair=>item(...pair)).join('');
    body='<header>'+heading+sensorStrip(key)+'</header>'+
      (shown(key+'Load')?'<div class="primary"><span class="number">'+field(key+'Load')+'</span>'+(preferences.charts?graph(key):'')+'</div>':'')+
      (metrics?'<div class="details metrics">'+metrics+'</div>':'');
  } else if(key==='ram') {
    const capacity='<div class="primary"><div class="capacity" title="已用 / 总容量"><b class="number">'+field('ramMain')+'</b><span class="total">'+field('ramOf')+'</span></div></div>';
    const metrics=[['可用','ramFree'],['速率','ramSpeed']].filter(([,id])=>shown(id)).map(([label,id])=>'<div class="row"><span class="key">'+label+'</span><b class="val">'+field(id)+'</b></div>').join('');
    body='<header>'+heading+'</header>'+(shown('ramPair')?capacity:'')+(shown('ramPercent')?ramMeter:'')+(metrics?'<div class="details">'+metrics+'</div>':'');
  } else if(key==='disk') {
    const rates=[['读取','diskRead'],['写入','diskWrite'],['总读写','diskThroughput']].filter(([,id])=>shown(id)).map(([label,id])=>'<div><span class="key">'+label+'</span><b class="val">'+field(id)+'</b></div>').join('');
    const activity=shown('active')?item('活动时间','active'):'';
    const health=shown('diskHealth')?item('健康度','diskHealth')+'<span class="key">'+field('diskStatus')+'</span>':'';
    body='<header>'+heading+'<span class="drive-name">'+field('volumes')+'</span>'+(shown('diskTemp')?'<span class="meta">'+field('diskTemp')+'</span>':'')+'</header>'+
      (rates?'<div class="disk-rates">'+rates+'</div>':'')+
      (activity || health?'<div class="drive-status">'+activity+health+'</div>':'')+
      '<div class="disk-foot">'+(shown('diskFree')?item('可用空间','diskFree'):'')+diskButton+'</div>';
  } else {
    const rates=[['↓ 下载','rx'],['↑ 上传','tx']].filter(([,id])=>shown(id)).map(([label,id])=>'<div class="row"><span class="key">'+label+'</span><b class="val">'+field(id)+'</b></div>').join('');
    body='<header>'+heading+'</header>'+(rates?'<div class="rate-list">'+rates+'</div>':'')+
      (shown('networkLine')?'<div class="device">'+field('networkLine')+'</div>':'');
  }
  return body+diagnostics(key,mode);
}
function layout(mode) {
  finishResize(false);
  const switched=activeMode!==mode;
  activeMode=mode; document.body.dataset.mode=detailed(mode)?'advanced':mode==='pro'?'normal':mode;
  applyType();
  document.body.dataset.density=preferences.density;
  strip.classList.toggle('no-charts',!preferences.charts);
  const visible=preferences.order.filter(key=>!preferences.hidden.includes(key));
  bridge.postMessage(visible.includes('gpu') && shown('directX')?'feature:on':'feature:off');
  strip.innerHTML=visible.map(key=>'<section id="card-'+key+'" data-device="'+key+'" class="module '+key+'">'+moduleContent(key,mode)+'</section>').join('');
  strip.classList.toggle('stable-rows',detailed(mode) || !!strip.querySelector('.diagnostics'));
  arrangeRows();
  detail.innerHTML='<header><h2>硬盘详情</h2><button class="controls" data-action="detail" aria-label="收起硬盘详情">×</button></header><dl>'+rows(diskFacts)+'</dl>';
  if(switched || !visible.includes('disk')) detailOpen=false;
  setDetail(detailOpen);
  const fields=Array.from(document.querySelectorAll('[data-field]'));
  classifyFields(fields);
  bindings=fields.map(el=>({el,key:el.dataset.field,inDetail:detail.contains(el),thermal:!!el.closest('.meta,.rotor'),primary:el.dataset.reading==='primary'}));
  trendPaths=new Map(Array.from(strip.querySelectorAll('[data-trend]'),el=>[el.dataset.trend,el]));
}
const groups = [
  [['cpuTemp','gpuTemp','diskTemp','memTemp','hotspot'],0,' °C'], [['gpuFan','cpuFan'],0,' RPM'],
  [['gpuLoad','cpuLoad','engine3D','engineCopy','encode','decode','diskHealth'],0,'%'], [['cpuPower','gpuPower'],1,' W'],
  [['cpuVoltage','gpuVoltage'],3,' V'],
  [['ramFree','ramUsed','installedRam','cache'],1,' GiB'], [['paged','nonpaged','compressed','gpuReserved'],0,' MiB'],[['ramReserved'],1,' MiB'], [['ramSpeed'],0,' MT/s'],
  [['diskTotal','diskOther','diskVolumeUsed','diskFree','diskUnallocated','rxTotal','txTotal','diskReadTotal','diskWriteTotal'],2,' GB'],
  [['idle'],2,'%'], [['readQueue','writeQueue'],2,' 个']
];
const num = (v,digits) => Number.isFinite(v) ? v.toFixed(digits) : '';
const unit = (v,digits,suffix) => Number.isFinite(v) ? num(v,digits)+suffix : '';
const pair = (a,b,digits,suffix) => Number.isFinite(a)&&Number.isFinite(b)?num(a,digits)+' / '+num(b,digits)+suffix:'';
const numberFormat=new Intl.NumberFormat(document.documentElement.lang);
function format(d) {
  const out={};
  for(const [ids,n,suffix] of groups) for(const id of ids) out[id]=unit(d[id],n,suffix);
  for(const id of ['cpu','gpu','disk','diskStatus','firmware','volumes','diskBus','diskLink','diskLinkMax','slots','formFactor','driverVersion','driverDate','directX','pci','nicModel','nicType','ipv4','ipv6']) out[id]=d[id] || '';
  out.sharedPair=pair(d.sharedGpu,d.sharedLimit,1,' GiB');
  if([d.vram,d.sharedGpu,d.vramTotal,d.sharedLimit].every(Number.isFinite)) out.gpuPair=pair(d.vram+d.sharedGpu,d.vramTotal+d.sharedLimit,1,' GiB');
  out.diskId=[d.diskNumber,d.volumes].filter(Boolean).join(' · ');
  out.formatPair=pair(d.diskTotal,d.formattedGB,1,' GB');
  out.active=Number.isFinite(d.idle)?unit(100-d.idle,1,'%'):'';
  out.latency=Number.isFinite(d.responseSeconds)?unit(d.responseSeconds*1000,2,' ms'):'';
  out.systemPage=d.systemDisk || d.pagefile?[d.systemDisk||'—',d.pagefile||'—'].join(' / '):'';
  out.mediaLink=[d.diskType,d.diskLink||d.diskBus].filter(Boolean).join(' · ');
  out.networkBits=pair(d.rx*8000,d.tx*8000,0,' Kbps');
  out.diskActivity=d.diskActivity||'';
  out.ramModified=unit(d.ramModified/1048576,0,' MiB');
  out.ramFreeZero=unit(d.ramFreeZero/1073741824,1,' GiB');out.standby=unit(d.standby,1,' GiB');
  for(const id of ['diskRead','diskWrite','rx','tx','rxPeak','txPeak','diskReadPeak','diskWritePeak']){
    if(d[id]>=1000) out[id]=unit(d[id]/1000,2,' GB/s');
    else if(d[id]>0 && d[id]<1) out[id]=unit(d[id]*1000,1,' kB/s');
    else out[id]=unit(d[id],2,' MB/s');
  }
  const mhz=detailed(activeMode);
  out.cpuMHz=mhz?unit(d.cpuMHz,0,' MHz'):unit(d.cpuMHz/1000,2,' GHz');
  for(const id of ['gpuClock','memClock']) out[id]=mhz?unit(d[id]*1000,0,' MHz'):unit(d[id],2,' GHz');
  out.vramPair=pair(d.vram,d.vramTotal,1,' GiB');
  const cores=d.cores||[];
  let busiest=-1;
  for(let i=0;i<cores.length;i++) {
    if(Number.isFinite(cores[i]) && (busiest<0 || cores[i]>cores[busiest])) busiest=i;
  }
  if(busiest>=0) out.busyCore='L'+busiest+' · '+unit(cores[busiest],0,'%');
  out.cpuNominal=unit(d.nominalMHz/1000,2,' GHz'); out.logicalCount=d.cores?.length || '';
  for(const id of ['cpuSockets','physicalCores','processCount','threadCount','handleCount'])
    out[id]=Number.isSafeInteger(d[id])?numberFormat.format(d[id]):'';
  for(const id of ['l1Cache','l2Cache','l3Cache']) {
    const bytes=d[id];
    if(bytes>0) out[id]=bytes>=1048576?numberFormat.format(bytes/1048576)+' MiB':numberFormat.format(bytes/1024)+' KiB';
  }
  if(typeof d.virtualizationEnabled==='boolean') out.virtualizationEnabled=d.virtualizationEnabled?'已启用':'已禁用';
  if(Number.isSafeInteger(d.uptimeSeconds)) out.uptimeSeconds=formatUptime(d.uptimeSeconds);
  out.ramMain=num(d.ramUsed,1);
  out.ramOf=unit(d.ramTotal,1,' GiB'); if(out.ramOf) out.ramOf='/ '+out.ramOf;
  out.ramPercent=unit(d.ramUsed/d.ramTotal*100,0,'%');
  out.commitPair=pair(d.commit,d.commitLimit,1,' GiB'); out.diskPair=pair(d.diskUsed,d.diskTotal,2,' GB');
  out.network=d.networkLabel || d.network || '';
  out.networkLine=[out.network,unit(d.linkMbps,0,' Mbps')].filter(Boolean).join(' · ');
  out.down=out.rx?'↓ '+out.rx:'';out.up=out.tx?'↑ '+out.tx:'';
  if(Number.isFinite(d.diskRead) && Number.isFinite(d.diskWrite)) {
    const rate=d.diskRead+d.diskWrite;
    out.diskThroughput=rate>0 && rate<1?unit(rate*1000,1,' kB/s'):unit(rate,2,' MB/s');
  }
  return out;
}
function plot(key) {
  const svg=strip.querySelector('.'+key+' .spark');
  if(!svg) return;
  const samples=history[key];
  let line='',area='',segment='',start=0,end=0;
  for(let i=0;i<=samples.length;i++) {
    const value=samples[i];
    if(Number.isFinite(value)) {
      end=(60-samples.length+i)*2;
      if(!segment) start=end;
      segment+=(segment?'L':'M')+end+','+(31-Math.max(0,Math.min(100,value))*.30).toFixed(1);
    } else if(segment) {
      line+=segment;area+=segment+'L'+end+',32L'+start+',32Z';segment='';
    }
  }
  svg.querySelector('.trace').setAttribute('d',line);
  svg.querySelector('.area').setAttribute('d',area);
}
let advancedHeightFrame=0,waitingForSample=false,measureRows=false;
// Measure after a layout change. Sensor refreshes only update the contents of these rows.
function measureAdvancedLayout(includeRows=true) {
  if(windowed || !strip.classList.contains('stable-rows')) return;
  measureRows=measureRows || includeRows;
  if(advancedHeightFrame) return;
  advancedHeightFrame=requestAnimationFrame(()=>{
    advancedHeightFrame=0;
    if(windowed || !strip.classList.contains('stable-rows') || resizeGesture) return;
    if(!latest.stamp){waitingForSample=true;return;}
    waitingForSample=false;
    const boxes=measureRows?Array.from(strip.children):[];
    measureRows=false;
    if(detailOpen) boxes.push(detail);
    for(const box of boxes) box.style.removeProperty('height');
    const headerHeight=document.querySelector('.bar-tools').getBoundingClientRect().height;
    const monitorHeight=displayHeight*(portraitDisplay ? 0.60 : 0.50)-headerHeight;
    const rowZoom=stripZoom;
    const rowLimit=Math.max(90,Math.floor(monitorHeight/rowZoom/Math.max(1,strip.children.length))-8);
    const heights=boxes.map(box=>{
      const natural=Math.ceil(parseFloat(getComputedStyle(box).height));
      return box===detail?natural:Math.min(natural,rowLimit);
    });
    boxes.forEach((box,i)=>{box.style.height=heights[i]+'px';});
    notifyHeight();
  });
}
function update(mode,d) {
  if(mode!==activeMode) layout(mode);
  const deviceChanged=latest.cpu!==d?.cpu || latest.gpu!==d?.gpu || latest.cores?.length!==d?.cores?.length;
  if(latest.gpu!==d?.gpu) history.gpu.length=0;
  const previousStatus=latest.sensorStatus,previousActive=latest.sensorActive;
  latest=d||{};
  if(!systemPage.hidden && systemGroup==='sensors' && (latest.sensorStatus!==previousStatus || latest.sensorActive!==previousActive)) renderSystem();
  const formatted=format(latest);
  for(const binding of bindings) {
    if(binding.inDetail && !detailOpen) continue;
    const {el,key}=binding, text=String(formatted[key]??'');
    const display=text || (latest.stamp && !binding.thermal?'—':'');
    if(binding.display!==display) {
      binding.display=display;
      const parts=(binding.primary || key==='cpuFan' || key==='gpuFan') && text.match(/^((?:[↓↑] )?[\d.,]+)\s*(%|(?:kB|MB|GB)\/s|MHz|GHz|RPM|GiB|GB|W|V)$/);
      if(parts) {
        const unitText=(parts[2]==='%'?'':' ')+parts[2];
        if(!el.lastElementChild) {
          const suffix=document.createElement('small');
          suffix.className='unit';
          el.replaceChildren(document.createTextNode(''),suffix);
        }
        el.firstChild.data=parts[1];
        if(el.lastElementChild.textContent!==unitText) el.lastElementChild.textContent=unitText;
      } else el.textContent=display;
    }
    if(key==='cpuMHz') {
      const label=el.parentElement.previousElementSibling, caption=latest.clockLabel||'报告频率';
      if(label && label.textContent!==caption) label.textContent=caption;
    }
    const title=key==='cpuMHz' && latest.clockLabel==='折算频率' ? 'Windows 处理器性能百分比 × 标称频率' : text || '当前没有传感器读数';
    const source=latest[key+'Source'];
    const tooltip=source?title+' · '+source:title;
    if(el.title!==tooltip) el.title=tooltip;
    if(key==='cpuPower' || key==='cpuTemp') {
      const hint=text||latest.cpuSourceHint||'';
      if(el.parentElement.title!==hint) el.parentElement.title=hint;
    }
  }
  for(const key of ['cpu','gpu']) {
    const heading=strip.querySelector('.'+key+' h2');
    if(heading && heading.title!==(latest[key]||'')) heading.title=latest[key]||'';
  }
  const meter=strip.querySelector('.meter span');
  if(meter) meter.style.width=formatted.ramPercent || '0%';
  drawTrends(latest,lastStamp!==latest.stamp);
  if(latest.stamp && lastStamp!==latest.stamp) {
    for(const k of ['cpu','gpu']) {
      if(lastStamp && latest.stamp-lastStamp>10000) history[k].length=0;
      history[k].push(latest[k+'Load']); if(history[k].length>60) history[k].shift();
    }
    lastStamp=latest.stamp;
  }
  plot('cpu');plot('gpu');
  const cores=strip.querySelector('.cores');
  if(cores) {
    const values=latest.cores || [];
    if(cores.children.length!==values.length) {
      cores.innerHTML=values.map((_,i)=>'<span><b></b><i></i><small>L'+i+'</small></span>').join('');
    }
    values.forEach((v,i)=>{
      const cell=cores.children[i], label=unit(v,0,'%');
      if(cell.firstChild.textContent!==label) cell.firstChild.textContent=label;
      const load=label||'0%';
      if(cell.style.getPropertyValue('--load')!==load) cell.style.setProperty('--load',load);
    });
  }
  if((waitingForSample || deviceChanged) && latest.stamp) measureAdvancedLayout();
}
function setDetail(open) {
  detailOpen=open;
  detail.hidden=!open;
  detail.style.removeProperty('height');
  if(open) measureAdvancedLayout(false);
  const trigger=strip.querySelector('.more-disk');
  if(trigger) {
    trigger.setAttribute('aria-expanded',String(open));
    trigger.textContent=open?'收起详情 ⌃':'硬盘详情 ⌄';
  }
}
document.addEventListener('click',e=>{
  const button=e.target.closest('[data-action]'); if(!button) return;
  if(button.dataset.action==='menu') setSystemPage(systemPage.hidden);
  else if(button.dataset.action==='detail') {
    if(!detailOpen) setEditor(false,false);
    setDetail(!detailOpen);
    if(detailOpen) update(activeMode,latest);
    if(!detailOpen) strip.querySelector('.more-disk')?.focus();
  }
});
document.addEventListener('contextmenu',e=>{if(e.target.closest('input')) return;e.preventDefault();setSystemPage(true);});
let lastHeightPixels,windowed=false;
let displayWidth=Math.round(screen.width*devicePixelRatio),displayHeight=screen.height;
let displayAspect=screen.width/screen.height,portraitDisplay=screen.height>screen.width,stripZoom=1;
function adaptDisplay({width,height,dpi,windowed:nextWindowed=false}) {
  if(!(width>0 && height>0 && dpi>0)) return;
  if(windowed!==nextWindowed) {
    windowed=nextWindowed;
    document.documentElement.classList.toggle('windowed',windowed);
    lastHeightPixels=undefined;
    detail.style.removeProperty('height');
    for(const row of strip.children) row.style.removeProperty('height');
  }
  displayWidth=width;
  displayAspect=width/height;
  portraitDisplay=height>width;
  displayHeight=height*96/dpi;
  arrangeRows();
  requestAnimationFrame(notifyHeight);
}
function notifyHeight() {
  if(windowed || resizeGesture) return;
  const rendered=panel.getBoundingClientRect().height;
  viewportBox.style.height=viewportBox.classList.contains('fitted-screen')?rendered+'px':'';
  const height=Math.ceil(rendered*devicePixelRatio);
  if(height!==lastHeightPixels) {lastHeightPixels=height;bridge.postMessage('height:'+height);}
}
new ResizeObserver(notifyHeight).observe(panel);
const uptimeValue=document.getElementById('uptime-value');
function formatUptime(seconds) {
  if(!Number.isSafeInteger(seconds) || seconds<0) return '—';
  const days=Math.floor(seconds/86400);
  const clock=[Math.floor(seconds/3600)%24,Math.floor(seconds/60)%60,seconds%60]
    .map(value=>String(value).padStart(2,'0')).join(':');
  return days?days+' 天 '+clock:clock;
}
function receiveHostMessage(e) {
  if(e.data?.theme==='light' || e.data?.theme==='dark') {
    document.documentElement.dataset.theme=e.data.theme;
    if(!editor.hidden && tab==='appearance') renderEditor();
  }
  if(e.data==='customize') setEditor(true);
  else if(typeof e.data==='string' && e.data.startsWith('select:')) selectProfile(e.data.slice(7));
  else if(e.data?.screenMetrics) adaptDisplay(e.data.screenMetrics);
  else if(e.data?.initialMode) {
    initializeProfiles(e.data.initialMode);
    if(e.data.showLanguageMenu) {systemGroup='language';setSystemPage(true);}
  }
  else if(e.data?.system) receiveSystem(e.data.system);
  else if(activeMode && e.data && Object.hasOwn(e.data,'data')) {
    uptimeValue.textContent=formatUptime(e.data.uptimeSeconds);
    update(activeMode,e.data.data);
  }
}
bridge.addEventListener('message',receiveHostMessage);
