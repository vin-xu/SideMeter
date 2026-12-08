'use strict';
const systemPage=document.getElementById('system-page');
const systemToggle=document.getElementById('system-menu');
const systemOptions=document.getElementById('system-options');
let systemGroup='display',systemState;

function setSystemPage(open,focus=true) {
  if(!open && systemPage.hidden) return;
  if(open) {
    finishResize(false);setEditor(false,false);setLibrary(false,false);setDetail(false);
    bridge.postMessage('system:read');
  }
  strip.inert=open;
  systemPage.hidden=!open;
  systemToggle.setAttribute('aria-expanded',String(open));
  document.getElementById('system-menu-label').textContent=open?'返回监控':'系统菜单';
  if(open) {
    renderSystem();
    if(focus) systemPage.querySelector('[data-group="'+systemGroup+'"]').focus({preventScroll:true});
  } else {
    arrangeRows();
    if(focus) systemToggle.focus({preventScroll:true});
  }
}
function receiveSystem(state) {
  systemState=state;
  if(!systemPage.hidden) renderSystem();
}
function renderSystem() {
  const previous=document.activeElement.dataset.command;
  systemPage.querySelectorAll('[data-group]').forEach(b=>b.setAttribute('aria-pressed',b.dataset.group===systemGroup));
  systemOptions.replaceChildren();
  if(!systemState){systemOptions.textContent='正在读取设备…';return;}
  function option(label,command,selected) {
    const button=document.createElement('button');
    button.textContent=label;button.title=label;button.dataset.command=command;
    if(typeof selected==='boolean') button.setAttribute('aria-pressed',String(selected));
    systemOptions.append(button);
    if(command===previous) button.focus({preventScroll:true});
  }
  if(systemGroup==='display' || systemGroup==='disk') {
    const display=systemGroup==='display',selected=systemState[systemGroup] || '';
    const devices=display?systemState.displays:systemState.disks;
    option(display?'自动选择副屏':'自动选择系统盘',systemGroup+':',!devices.some(device=>device.key===selected));
    for(const device of devices) option(device.label,systemGroup+':'+device.key,device.key===selected);
  } else if(systemGroup==='sensors') {
    const active=Boolean(latest.sensorActive);
    const status=document.createElement('p');
    status.textContent=latest.sensorStatus||'未启用';
    if(latest.sensorSetup==='confirm') {
      option('安装并开始采集','sensors:install');
      option('取消','sensors:off');
    } else if(latest.sensorSetup!=='installing') {
      option(active?'停止采集':'启用硬件传感器',active?'sensors:off':'sensors:on');
    }
    systemOptions.append(status);
  } else if(systemGroup==='storage') {
    const path=document.createElement('p');
    path.textContent=formatMessage('当前目录：{0}',systemState.storageFolder);
    const help=document.createElement('p');
    help.textContent='选择下次启动的位置。各目录分别保留自己的设置和方案。';
    for(const [mode,label] of [['auto','自动选择'],['portable','程序目录'],['user','用户目录']])
      option(label,'storage:'+mode,systemState.storageMode===mode);
    systemOptions.append(path,help);
  } else if(systemGroup==='about') {
    const credit=document.createElement('p');
    credit.textContent='SideMeter 1.0.3 · Vincent Xu · MIT';
    option('官方仓库','repository');
    systemOptions.append(credit);
  } else if(systemGroup==='language') {
    for(const [code,name] of Object.entries(systemState.languages)) option(name,'language:'+code,code===systemState.language);
  } else if(systemGroup==='theme') {
    option('深色','theme:dark',systemState.theme==='dark');
    option('浅色','theme:light',systemState.theme==='light');
  } else if(systemGroup==='reserve') {
    option('预留顶部空间','reserve:on',systemState.reserve);
    option('独立窗口','reserve:off',!systemState.reserve);
  }
}
systemPage.addEventListener('click',e=>{
  const b=e.target.closest('button');
  if(!b) return;
  if(b.dataset.group){systemGroup=b.dataset.group;renderSystem();}
  else if(b.dataset.command) bridge.postMessage('system:'+b.dataset.command);
});
document.addEventListener('keydown',e=>{
  if(e.key==='Escape' && !systemPage.hidden){e.preventDefault();setSystemPage(false);}
});
