'use strict';
const editor=document.getElementById('editor');
const content=document.getElementById('edit-content');
const statusLine=document.getElementById('edit-status');
const toggle=document.getElementById('edit-toggle');
let preferences,tab='modules',selectedDevice='cpu',beforeReset=null;
function setEditor(open,focus=true) {
  if(open && !library) return;
  if(open) setLibrary(false,false);
  if(open) setSystemPage(false,false);
  if(open) setDetail(false);
  editor.hidden=!open;
  toggle.setAttribute('aria-expanded',String(open));
  if(open) {
    renderEditor();
    if(focus) editor.querySelector('[data-tab="'+tab+'"]').focus();
  } else if(focus) toggle.focus();
}
function pressed(attr,key,text,active) {
  return '<button '+attr+'="'+key+'" aria-pressed="'+active+'">'+text+'</button>';
}
function moduleRow(key,index) {
  const name=deviceNames[key][1], checked=!preferences.hidden.includes(key);
  const move=(delta,label,arrow,disabled)=>'<button data-move="'+delta+'" data-device="'+key+'" aria-label="'+label+' '+name+'" title="'+label+'" '+(disabled?'disabled':'')+'>'+arrow+'</button>';
  const last=checked && preferences.hidden.length===deviceKeys.length-1;
  return '<div class="module-option '+key+'"><label title="'+(last?'至少保留一个模块':name)+'"><input type="checkbox" data-visible="'+key+'" '+(checked?'checked ':'')+(last?'disabled':'')+'>'+icon(deviceNames[key][0])+name+'</label>'+
    move(-1,'前移','←',index===0)+move(1,'后移','→',index===deviceKeys.length-1)+'</div>';
}
function updateResetButton() {
  const button=document.getElementById('edit-reset');
  const profile=currentProfile();
  const undo=profile?beforeReset:presetResetUndo.has(activeMode);
  button.textContent=undo?'撤销恢复':profile?'恢复基础预设':formatMessage('恢复「{0}」默认设置',modeLabels[activeMode]);
  button.disabled=!undo && !profile && !library.presets[activeMode];
}
function renderEditor(message=currentProfile()?'调整自动保存到当前方案':'调整自动保存到当前预设') {
  const active=document.activeElement;
  const focusAttr=['data-visible','data-move','data-field-toggle','data-filter','data-charts'].find(a=>content.contains(active)&&active.hasAttribute(a));
  const selector=focusAttr?'['+focusAttr+'="'+active.getAttribute(focusAttr)+'"]'+(active.dataset.device?'[data-device="'+active.dataset.device+'"]':''):null;
  document.querySelectorAll('[data-tab]').forEach(b=>b.setAttribute('aria-pressed',b.dataset.tab===tab));
  if(tab==='modules') {
    content.innerHTML='<div class="module-order">'+preferences.order.map(moduleRow).join('')+'</div><div class="width-setting">拖动卡片之间的竖线调整宽度。<button id="reset-widths" '+(Object.keys(preferences.space).length?'':'disabled')+'>恢复默认宽度</button></div>';
  } else if(tab==='fields') {
    const visible=preferences.order.filter(key=>!preferences.hidden.includes(key));
    if(!visible.includes(selectedDevice)) selectedDevice=visible[0];
    content.innerHTML='<div class="device-filters" role="group" aria-label="选择模块">'+visible.map(k=>pressed('data-filter',k,deviceNames[k][1],k===selectedDevice)).join('')+'</div>'+
      '<div class="field-options">'+fieldChoices[selectedDevice].map(([label,id])=>'<label><input type="checkbox" data-field-toggle="'+id+'" '+(shown(id)?'checked':'')+'>'+label+'</label>').join('')+'</div>';
  } else {
    content.innerHTML='<div class="appearance"><label><input type="checkbox" data-charts="" '+(preferences.charts?'checked':'')+'>显示波形与负载图</label></div>'+typeControls();
  }
  statusLine.textContent=message;
  updateResetButton();
  if(selector) {
    const next=content.querySelector(selector);
    if(next && !next.disabled) next.focus({preventScroll:true});
    else if(next) next.parentElement.querySelector('button:not(:disabled)')?.focus({preventScroll:true});
  }
}
function applyPreferences(message,keepUndo=false) {
  if(!keepUndo) beforeReset=null;
  message=savePreferences(message);
  layout(activeMode);update(activeMode,latest);renderEditor(message);
}
function setMembership(list,id,include) {
  return include?[...new Set([...list,id])]:list.filter(key=>key!==id);
}
document.querySelector('.bar-tools').addEventListener('click',e=>{
  const mode=e.target.closest('[data-mode-choice]')?.dataset.modeChoice;
  if(mode && library) selectProfile(mode);
});
toggle.onclick=()=>setEditor(editor.hidden);
document.getElementById('edit-done').onclick=()=>setEditor(false);
editor.addEventListener('click',e=>{
  const button=e.target.closest('button');
  if(!button) return;
  const d=button.dataset;
  if(d.tab){tab=d.tab;renderEditor();return;}
  if(d.filter){selectedDevice=d.filter;renderEditor();return;}
  if(button.id==='reset-widths'){preferences.space={};applyPreferences('已恢复默认宽度');return;}
  if(d.move){
    const index=preferences.order.indexOf(d.device), to=index+Number(d.move);
    if(to<0 || to>=deviceKeys.length) return;
    preferences.order.splice(to,0,...preferences.order.splice(index,1));
    applyPreferences(formatMessage('{0}已移至第 {1} 位',deviceNames[d.device][1],to+1));return;
  }
  if(button.id==='edit-reset'){
    if(!currentProfile()) renderEditor(togglePresetDefaults(activeMode));
    else if(beforeReset) {preferences=beforeReset;beforeReset=null;applyPreferences('已撤销恢复');}
    else {beforeReset=preferences;preferences=defaults(activeMode);applyPreferences(formatMessage('已恢复为{0}预设的布局',modeLabels[activeMode]),true);}
    return;
  }
});
editor.addEventListener('change',e=>{
  const input=e.target,d=input.dataset;
  if(d.visible) preferences.hidden=setMembership(preferences.hidden,d.visible,!input.checked);
  else if(d.fieldToggle) preferences.omit=setMembership(preferences.omit,d.fieldToggle,!input.checked);
  else if(input.hasAttribute('data-charts')) preferences.charts=input.checked;
  else return;
  applyPreferences();
});
document.addEventListener('keydown',e=>{
  if(e.key!=='Escape') return;
  if(!editor.hidden) setEditor(false);
  else if(detailOpen){setDetail(false);strip.querySelector('.more-disk')?.focus();}
});
bridge.postMessage('ready');
