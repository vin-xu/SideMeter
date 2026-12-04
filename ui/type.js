'use strict';
const typeGroups={primary:'主读数',thermal:'温度与风扇',secondary:'辅助读数'};
const darkPalette=['#EDF5FA','#82EAD0','#80CAFF','#B7A0FF','#FFC17D','#FF9CA9'];
const lightPalette=['#192C38','#006856','#215F93','#65419A','#894B10','#963953'];
const hexColor=/^#[0-9a-f]{6}$/i;
let typeGroup='primary';
function readType(saved) {
  const result={};
  for(const key of Object.keys(typeGroups)) {
    const color=saved?.[key]?.color;
    if(typeof color==='string' && hexColor.test(color)) result[key]={color};
  }
  return result;
}
function applyType() {
  const panel=document.getElementById('panel');
  for(const key of Object.keys(typeGroups)) {
    const value=preferences.type[key]?.color;
    const name='--'+key+'-color';
    if(value) panel.style.setProperty(name,value);
    else panel.style.removeProperty(name);
    panel.classList.toggle('custom-'+key+'-color',Boolean(value));
  }
}
function classifyFields(nodes) {
  for(const node of nodes) {
    const key=node.dataset.field;
    const thermal=key.endsWith('Temp') || key.endsWith('Fan') || key==='hotspot';
    node.dataset.reading=thermal?'thermal':node.closest('.number,.compact-value,.disk-rates,.rate-list')?'primary':'secondary';
  }
}
function typeControls() {
  const palette=document.documentElement.dataset.theme==='light'?lightPalette:darkPalette;
  const value=preferences.type[typeGroup]||{};
  const color=value.color || '';
  return '<div class="type-settings"><div class="choices" role="group" aria-label="调整哪类文字">'+Object.entries(typeGroups).map(([key,label])=>pressed('data-type-group',key,label,key===typeGroup)).join('')+'</div>'+
    '<div class="type-tools">'+
    '<div class="swatches" role="group" aria-label="文字颜色">'+palette.map(c=>'<button style="--swatch:'+c+'" aria-label="文字颜色 '+c+'" title="'+c+'" data-swatch="'+c+'" aria-pressed="'+(color.toUpperCase()===c)+'"></button>').join('')+'</div>'+
    '<label>颜色 <input id="type-color" type="text" maxlength="7" placeholder="#RRGGBB" value="'+color+'" spellcheck="false"></label><button data-type-apply>应用颜色</button><button data-type-reset>恢复默认颜色</button></div></div>';
}
function saveType(message) {
  beforeReset=null;
  statusLine.textContent=savePreferences(message);
  updateResetButton();
}
function applyTypedColor() {
  const input=document.getElementById('type-color');
  const color=input.value.trim().replace(/^#?/,'#').toUpperCase();
  if(!hexColor.test(color)){
    input.setAttribute('aria-invalid','true');statusLine.textContent='请输入六位十六进制颜色，例如 #82EAD0';input.focus();return;
  }
  input.removeAttribute('aria-invalid');input.value=color;
  preferences.type[typeGroup]={color};
  applyType();saveType('文字颜色已保存');
  document.querySelectorAll('[data-swatch]').forEach(b=>b.setAttribute('aria-pressed',b.dataset.swatch===color));
}
const typeEditor=document.getElementById('editor');
typeEditor.addEventListener('click',e=>{
  const b=e.target.closest('button');
  if(!b) return;
  if(b.dataset.typeGroup){typeGroup=b.dataset.typeGroup;renderEditor();content.querySelector('[data-type-group="'+typeGroup+'"]').focus();}
  if(b.dataset.swatch){document.getElementById('type-color').value=b.dataset.swatch;applyTypedColor();}
  if(b.hasAttribute('data-type-apply')) applyTypedColor();
  if(b.hasAttribute('data-type-reset')){
    delete preferences.type[typeGroup];
    applyType();saveType('已恢复默认颜色');renderEditor(statusLine.textContent);
    content.querySelector('[data-type-reset]').focus();
  }
});
typeEditor.addEventListener('keydown',e=>{
  if(e.target.id==='type-color' && e.key==='Enter'){e.preventDefault();applyTypedColor();}
});
