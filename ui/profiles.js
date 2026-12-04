'use strict';
const profileStoreKey='neon.profiles.v2';
const profilePanel=document.getElementById('profile-panel');
const profileToggle=document.getElementById('profile-toggle');
const profileList=document.getElementById('profile-list');
const profileName=document.getElementById('profile-name');
const profileStatus=document.getElementById('profile-status');
let library,removedBatch,managingProfiles=false;
const manageProfiles=document.getElementById('profile-manage');
const selectAllProfiles=document.getElementById('profile-select-all');
const deleteProfiles=document.getElementById('profile-delete');
const presetResetUndo=new Map();
function currentProfile() {return library.profiles.find(p=>p.id===library.active);}
function makeProfile(name,base,prefs) {
  return {id:'p-'+crypto.randomUUID(),name,base,prefs:normalizePreferences(base,prefs)};
}
function readStored(key) {
  try {return JSON.parse(localStorage.getItem(key));} catch {return null;}
}
function writeLibrary() {
  let saved=true;
  try {localStorage.setItem(profileStoreKey,JSON.stringify(library));}
  catch {saved=false;}
  document.getElementById('save-error').hidden=saved;
  return saved;
}
function publishSelection() {
  const profiles=library.profiles.map(({id,name})=>({id,name}));
  bridge.postMessage('profiles:'+JSON.stringify({active:library.active,basis:activeMode,profiles}));
}
function initializeProfiles(previousMode) {
  const fallback=Object.hasOwn(modeLabels,previousMode)?previousMode:'pro';
  const stored=readStored(profileStoreKey);
  library={active:fallback,profiles:[],presets:{},professionalPresetVersion:2,cpuFieldsVersion:1};
  if(Array.isArray(stored?.profiles)) {
    for(const mode of Object.keys(modeLabels)) {
      if(stored.presets?.[mode]) {
        const prefs=normalizePreferences(mode,stored.presets[mode]);
        if(mode==='pro' && (stored.professionalPresetVersion||0)<2)
          prefs.omit=prefs.omit.filter(id=>id!=='vramPair');
        if(JSON.stringify(prefs)!==JSON.stringify(defaults(mode))) library.presets[mode]=prefs;
      }
    }
    const ids=new Set();
    for(const p of stored.profiles) {
      if(typeof p?.id!=='string' || !/^p-[0-9a-f-]{36}$/i.test(p.id) || ids.has(p.id) || !Object.hasOwn(modeLabels,p.base) || typeof p.name!=='string' || !p.name.trim()) continue;
      ids.add(p.id);
      const prefs=normalizePreferences(p.base,p.prefs);
      if(!stored.presets) {
        const oldWeights=p.base==='basic'?{cpu:1,gpu:1,ram:1,disk:1,net:1}:{cpu:1.25,gpu:1.6,ram:.9,disk:1.3,net:.9};
        prefs.space={...oldWeights,...prefs.space};
      }
      if(!stored.professionalPresetVersion && p.base==='pro') prefs.presentation='advanced';
      if(!stored.cpuFieldsVersion && p.base!=='advanced' && prefs.presentation!=='advanced')
        prefs.omit=[...new Set([...prefs.omit,...cpuSystemFields.map(([,id])=>id)])];
      library.profiles.push({id:p.id,name:p.name.trim().slice(0,32),base:p.base,prefs});
    }
    if(ids.has(stored.active) || Object.hasOwn(modeLabels,stored.active)) library.active=stored.active;
  } else {
    for(const base of ['basic','normal','advanced']) {
      const old=readStored('neon.layout.v1.'+base);
      if(!old || typeof old!=='object' || Array.isArray(old)) continue;
      library.presets[base]=legacyPreferences(base,old);
    }
  }
  selectProfile(library.active);
}
function syncSelection() {
  const p=currentProfile();
  document.querySelectorAll('[data-mode-choice]').forEach(b=>b.setAttribute('aria-pressed',b.dataset.modeChoice===library.active));
  profileToggle.classList.toggle('selected-profile',Boolean(p));
  profileToggle.textContent=(p?'我的方案 · '+p.name:'我的方案')+' ▾';
  profileToggle.title=p?formatMessage('当前方案：{0}，点击切换或管理',p.name):'切换或管理自定义方案';
  document.getElementById('edit-title').textContent='自定义 · '+(p?p.name:modeLabels[activeMode]);
}
function selectProfile(id,keepPanel=false) {
  const p=library.profiles.find(entry=>entry.id===id);
  if(!p && !Object.hasOwn(modeLabels,id)) return;
  finishResize(false);
  setSystemPage(false,false);
  if(!keepPanel) setLibrary(false,false);
  const base=p?p.base:id;
  library.active=id;
  preferences=normalizePreferences(base,p?p.prefs:library.presets[base]);
  beforeReset=null;
  setDetail(false);
  layout(base);update(base,latest);syncSelection();
  if(!editor.hidden) renderEditor();
  writeLibrary();publishSelection();
}
function taken(name,exceptId) {
  const value=name.trim().toLocaleLowerCase();
  return Object.values(modeLabels).some(label=>label.toLocaleLowerCase()===value) ||
    library.profiles.some(p=>p.id!==exceptId && p.name.toLocaleLowerCase()===value);
}
function availableName(stem) {
  if(!taken(stem)) return stem;
  let n=2;
  while(taken(stem+' '+n)) n++;
  return stem+' '+n;
}
function togglePresetDefaults(mode) {
  const previous=presetResetUndo.get(mode);
  if(previous) {
    library.presets[mode]=previous;
    presetResetUndo.delete(mode);
  } else if(library.presets[mode]) {
    presetResetUndo.set(mode,library.presets[mode]);
    delete library.presets[mode];
  } else return;
  if(library.active===mode) {
    preferences=normalizePreferences(mode,library.presets[mode]);
    layout(mode);update(mode,latest);
  }
  const action=previous?'已撤销恢复':'已恢复默认设置';
  return writeLibrary()?modeLabels[mode]+' · '+action:'设置已应用，本次保存失败';
}
function savePreferences(message) {
  const p=currentProfile(), saved=normalizePreferences(activeMode,preferences);
  if(p) p.prefs=saved;
  else {
    presetResetUndo.delete(activeMode);
    if(JSON.stringify(saved)===JSON.stringify(defaults(activeMode))) delete library.presets[activeMode];
    else library.presets[activeMode]=saved;
  }
  return writeLibrary()?message:'方案已应用，本次保存失败';
}
function renderLibrary(message='') {
  const current=currentProfile();
  if(!library.profiles.length) managingProfiles=false;
  profileList.replaceChildren();
  profileList.setAttribute('aria-label',managingProfiles?'选择要删除的方案':'切换已存方案');
  if(!library.profiles.length) profileList.textContent='暂无自定义方案';
  for(const p of library.profiles) {
    if(managingProfiles) {
      const label=document.createElement('label'),box=document.createElement('input');
      box.type='checkbox';box.value=p.id;
      label.append(box,p.name+(p.id===library.active?'（当前）':''));
      profileList.append(label);
      continue;
    }
    const b=document.createElement('button');
    b.type='button';b.dataset.profile=p.id;b.textContent=p.name;
    b.title=p.name+' · '+formatMessage('基于{0}',modeLabels[p.base]);b.setAttribute('aria-pressed',p.id===library.active);
    profileList.append(b);
  }
  profileName.placeholder=availableName(current?'方案副本':formatMessage('{0}方案',modeLabels[activeMode]));
  document.getElementById('profile-rename').hidden=!current;
  document.getElementById('profile-form').hidden=managingProfiles;
  manageProfiles.hidden=!library.profiles.length;
  manageProfiles.textContent=managingProfiles?'完成管理':'批量管理';
  manageProfiles.setAttribute('aria-pressed',String(managingProfiles));
  selectAllProfiles.hidden=deleteProfiles.hidden=!managingProfiles;
  updateBatchSelection();
  document.getElementById('profile-undo').hidden=!removedBatch;
  profileStatus.textContent=message;
}
function setLibrary(open,focus=true) {
  if(!open && profilePanel.hidden) return;
  if(open) {
    if(!library) return;
    finishResize(false);setEditor(false,false);setSystemPage(false,false);setDetail(false);
    managingProfiles=false;profileName.value='';renderLibrary();
  }
  profilePanel.hidden=!open;profileToggle.setAttribute('aria-expanded',String(open));
  strip.inert=open || !systemPage.hidden;
  if(!strip.inert) arrangeRows();
  if(open && focus) (profileList.querySelector('[aria-pressed=true]')||profileList.querySelector('button')||profileName).focus({preventScroll:true});
  else if(!open && focus) profileToggle.focus({preventScroll:true});
}
function checkedName(suggest,exceptId) {
  const name=profileName.value.trim() || (suggest?profileName.placeholder:'');
  if(name && !taken(name,exceptId)) return name;
  profileStatus.textContent=name?'这个名称已被使用':'请输入新名称';
  profileName.focus();profileName.select();
}
profileToggle.onclick=()=>setLibrary(profilePanel.hidden);
document.getElementById('edit-copy').onclick=()=>{setLibrary(true,false);profileName.focus();};
profileName.addEventListener('input',()=>{profileStatus.textContent='';});
profileList.addEventListener('click',e=>{
  const b=e.target.closest('[data-profile]');
  if(b){selectProfile(b.dataset.profile);profileToggle.focus({preventScroll:true});}
});
document.getElementById('profile-form').onsubmit=e=>{
  e.preventDefault();
  const name=checkedName(true);
  if(!name) return;
  const p=makeProfile(name,activeMode,preferences);
  library.profiles.push(p);selectProfile(p.id);setEditor(true);
};
document.getElementById('profile-rename').onclick=()=>{
  const p=currentProfile();if(!p) return;
  const name=checkedName(false,p.id);if(!name) return;
  p.name=name;syncSelection();publishSelection();
  const saved=writeLibrary();profileName.value='';renderLibrary(saved?'已重命名':'本次保存失败');
};
function updateBatchSelection() {
  const count=profileList.querySelectorAll('input:checked').length;
  deleteProfiles.textContent=count?formatMessage('删除所选（{0}）',count):'删除所选';
  deleteProfiles.disabled=count===0;
  selectAllProfiles.textContent=count && count===library.profiles.length?'取消全选':'全选';
}
manageProfiles.onclick=()=>{
  managingProfiles=!managingProfiles;renderLibrary();
  if(managingProfiles) profileList.querySelector('input')?.focus();
};
profileList.addEventListener('change',updateBatchSelection);
selectAllProfiles.onclick=()=>{
  const check=!!profileList.querySelector('input:not(:checked)');
  for(const box of profileList.querySelectorAll('input')) box.checked=check;
  updateBatchSelection();
};
deleteProfiles.onclick=()=>{
  const ids=new Set(Array.from(profileList.querySelectorAll('input:checked'),box=>box.value));
  if(!ids.size) return;
  const entries=library.profiles.map((profile,index)=>({profile,index})).filter(e=>ids.has(e.profile.id));
  const active=ids.has(library.active)?currentProfile():null;
  removedBatch={entries,active};
  library.profiles=library.profiles.filter(p=>!ids.has(p.id));
  if(active) selectProfile(active.base,true);
  else {writeLibrary();publishSelection();}
  profileName.value='';renderLibrary(formatMessage('已删除 {0} 个方案',entries.length));
  document.getElementById('profile-undo').focus();
};
document.getElementById('profile-undo').onclick=()=>{
  if(!removedBatch) return;
  const {entries,active}=removedBatch;
  for(const {profile,index} of entries){
    profile.name=availableName(profile.name);library.profiles.splice(index,0,profile);
  }
  removedBatch=null;
  if(active && library.active===active.base) selectProfile(active.id,true);
  else {writeLibrary();publishSelection();}
  renderLibrary(formatMessage('已恢复 {0} 个方案',entries.length));
  manageProfiles.focus();
};
document.addEventListener('keydown',e=>{
  if(e.key==='Escape' && !profilePanel.hidden){e.preventDefault();setLibrary(false);}
});
