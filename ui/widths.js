'use strict';
let resizeGesture=null, lastViewportWidth;
// Compact rows grow when a live reading first wraps. Keep that space for shorter
// readings until the user changes the layout, so the docked work area stays still.
const liveRowSizes=new ResizeObserver(entries=>{
  for(const {target,contentRect} of entries) {
    if(target.isConnected && contentRect.height>0 && !resizeGesture && !windowed &&
       contentRect.height>(parseFloat(target.style.minHeight)||0))
      target.style.minHeight=contentRect.height+'px';
  }
});

function cardWeight(card) {
  return preferences.space[card.dataset.device] ?? Number(getComputedStyle(card).getPropertyValue('--weight'));
}
function weightRow(row) {
  const cards=Array.from(row.querySelectorAll('.module'));
  const total=cards.reduce((sum,c)=>sum+cardWeight(c),0);
  cards.forEach(card=>{card.style.flexGrow=total?100*cardWeight(card)/total:1;});
}
function boundsFor(handle) {
  const left=handle.previousElementSibling,right=handle.nextElementSibling;
  const width=left.getBoundingClientRect().width/stripZoom;
  const total=width+right.getBoundingClientRect().width/stripZoom;
  const min=parseFloat(getComputedStyle(left).flexBasis);
  const max=total-parseFloat(getComputedStyle(right).flexBasis);
  return {left,right,width,min,max,total};
}
function labelHandle(handle) {
  const {width,min,max,total}=boundsFor(handle);
  for(const [attr,value] of [['min',min],['max',max],['now',width]]) {
    handle.setAttribute('aria-value'+attr,Math.round(100*value/total));
  }
  handle.setAttribute('aria-valuetext',formatMessage('左侧模块宽 {0} 像素',Math.round(width)));
}
function splitter(left,right) {
  const handle=document.createElement('div');
  handle.className='splitter';handle.tabIndex=0;
  handle.setAttribute('role','separator');handle.setAttribute('aria-orientation','vertical');
  handle.setAttribute('aria-controls',left.id+' '+right.id);
  const names=[left,right].map(c=>deviceNames[c.dataset.device][1]).join('与');
  handle.title=formatMessage('拖动调整{0}的宽度，也可使用左右方向键',names);
  handle.setAttribute('aria-label',formatMessage('调整{0}的宽度',names));
  return handle;
}
// Widths are design pixels at 100%. Header sensors, units and graph positions remain in the same layout.
const normalMinimum={cpu:255,gpu:255,ram:185,disk:260,net:235};
const basicMinimum={cpu:195,gpu:195,ram:170,disk:182,net:185};
function arrangeRows() {
  if(!activeMode || strip.hidden) return;
  const cards=Array.from(strip.querySelectorAll('.module'));
  if(!cards.length) return;
  const singleRow=!windowed && displayWidth>=1080;
  const viewport=viewportBox.clientWidth;
  if(!viewport) return;
  const minimum=activeMode==='basic'?basicMinimum:normalMinimum;
  const minimums=cards.map(card=>minimum[card.dataset.device]);
  // The same aspect ratio maps to the same design surface at 1080p and 4K, independent of Windows DPI.
  // Ultrawide monitors keep the extra horizontal room. The visible cards determine the minimum surface.
  const reference=portraitDisplay?1360:Math.max(1920,1080*displayAspect);
  const required=Math.max(...minimums)*cards.length+10*(cards.length-1)+24;
  const fit=singleRow?viewport/Math.max(reference,required):1;
  stripZoom=fit*preferences.scale/100;
  // The card transform fits one row. Menus should still be readable at the
  // monitor's Windows text scale, even when fitting the cards shrinks the panel.
  const panelScale=singleRow?stripZoom:1;
  const portraitBoost=!windowed && portraitDisplay?1+Math.min(1,Math.max(0,(displayWidth-1080)/1080))*.5:1;
  panel.classList.toggle('large-portrait',!windowed && portraitDisplay && displayWidth>=2160);
  const menuScale=Math.max(1,panelScale*portraitBoost);
  panel.style.setProperty('--menu-zoom',menuScale/panelScale);
  viewportBox.classList.toggle('fitted-screen',singleRow);
  panel.style.width=singleRow?(viewport/stripZoom)+'px':'';
  panel.style.transform=singleRow?'scale('+stripZoom+')':'';
  strip.style.zoom=singleRow?1:stripZoom;
  if(!singleRow) viewportBox.style.height='';
  cards.forEach((card,i)=>{
    if(singleRow) card.style.setProperty('--floor',minimums[i]+'px');
    else card.style.removeProperty('--floor');
  });
  const style=getComputedStyle(strip);
  const available=parseFloat(style.width)-parseFloat(style.paddingLeft)-parseFloat(style.paddingRight);
  if(!(available>0)) return;
  const gap=parseFloat(style.getPropertyValue('--divider'));
  // Measure in the strip's own CSS pixels, after both Windows DPI and the user's zoom.
  const preferred=windowed?Math.max(...minimums):(activeMode==='basic'?150:(portraitDisplay && activeMode!=='normal'?242:202));
  const columns=Math.max(1,Math.floor((available+gap)/(preferred+gap)));
  const count=singleRow?1:Math.ceil(cards.length/columns);
  if(strip.children.length!==count || !strip.firstElementChild.matches('.module-row')) {
    const rows=document.createDocumentFragment();
    let index=0;
    for(let r=0;r<count;r++){
      const row=document.createElement('div');
      row.className='module-row';
      const take=Math.ceil((cards.length-index)/(count-r));
      for(let c=0;c<take;c++,index++){
        if(c) row.append(splitter(cards[index-1],cards[index]));
        row.append(cards[index]);
      }
      rows.append(row);
    }
    strip.replaceChildren(rows);
  }
  liveRowSizes.disconnect();
  for(const row of strip.children){
    row.style.removeProperty('min-height');
    if(!windowed && !strip.classList.contains('stable-rows')) liveRowSizes.observe(row);
    const members=Array.from(row.querySelectorAll('.module'));
    const cardSpace=available-gap*(members.length-1);
    const floors=members.map(card=>parseFloat(getComputedStyle(card).getPropertyValue('--floor')));
    const equalWidth=cardSpace/members.length;
    const floorScale=singleRow?1:Math.min(1,.8*equalWidth/Math.max(...floors));
    row.classList.toggle('fitted',singleRow);
    row.style.setProperty('--floor-scale',floorScale);
    // flex-grow divides only the space above each card's individual minimum.
    const extra=floors.map(floor=>Math.max(0,equalWidth-floor*floorScale));
    const total=extra.reduce((sum,width)=>sum+width,0);
    members.forEach((card,i)=>card.style.setProperty('--weight',total?members.length*extra[i]/total:1));
    row.classList.toggle('narrow',!singleRow && cardSpace/members.length<180);
    weightRow(row);
  }
  strip.querySelectorAll('.splitter').forEach(labelHandle);
  measureAdvancedLayout();
}
function startResize(handle) {
  const b=boundsFor(handle);
  if(b.max-b.min<1) return null;
  if(!Array.from(handle.parentElement.children).some(c=>c.matches('.module') && cardWeight(c)>0)) {
    handle.parentElement.querySelectorAll('.module').forEach(c=>{preferences.space[c.dataset.device]=1;});
  }
  return {...b,handle,weight:cardWeight(b.left)+cardWeight(b.right)};
}
function moveResize(g,delta) {
  const part=Math.max(0,Math.min(1,(g.width+delta-g.min)/(g.max-g.min)));
  preferences.space[g.left.dataset.device]=g.weight*part;
  preferences.space[g.right.dataset.device]=g.weight*(1-part);
  weightRow(g.handle.parentElement);
  g.handle.parentElement.querySelectorAll('.splitter').forEach(labelHandle);
}
function saveWidths() {
  beforeReset=null;
  const message=savePreferences('已保存当前方案的模块宽度');
  if(!editor.hidden) renderEditor(message);
}
function finishResize(save) {
  if(!resizeGesture) return;
  const g=resizeGesture;resizeGesture=null;
  if(g.handle.hasPointerCapture(g.id)) g.handle.releasePointerCapture(g.id);
  document.body.classList.remove('resizing');
  if(save && g.moved && Math.abs(boundsFor(g.handle).width-g.width)>.1) saveWidths();
  else {
    preferences.space=g.original;
    if(g.handle.isConnected) {
      weightRow(g.handle.parentElement);
      g.handle.parentElement.querySelectorAll('.splitter').forEach(labelHandle);
    }
  }
  requestAnimationFrame(()=>{arrangeRows();notifyHeight();});
}
strip.addEventListener('pointerdown',e=>{
  const handle=e.target.closest('.splitter');
  if(!handle || !e.isPrimary || e.button!==0 || resizeGesture) return;
  const original={...preferences.space},g=startResize(handle);
  if(!g) return;
  handle.setPointerCapture(e.pointerId);handle.focus({preventScroll:true});
  resizeGesture={...g,original,id:e.pointerId,start:e.clientX,moved:false};
  document.body.classList.add('resizing');e.preventDefault();
});
strip.addEventListener('pointermove',e=>{
  const g=resizeGesture;
  if(!g || e.pointerId!==g.id || e.clientX===g.start && !g.moved) return;
  g.moved=true;moveResize(g,(e.clientX-g.start)/stripZoom);
});
for(const type of ['pointerup','pointercancel','lostpointercapture']) strip.addEventListener(type,e=>{
  if(resizeGesture?.id===e.pointerId) finishResize(type==='pointerup');
});
strip.addEventListener('keydown',e=>{
  if(resizeGesture && e.key==='Escape'){e.stopPropagation();finishResize(false);return;}
  const handle=e.target.closest('.splitter');
  if(!handle || !['ArrowLeft','ArrowRight'].includes(e.key)) return;
  e.preventDefault();
  const g=startResize(handle);
  if(g) {
    const step=(e.key==='ArrowLeft'?-1:1)*(e.shiftKey?24:8);
    if(Math.abs(Math.min(g.max,Math.max(g.min,g.width+step))-g.width)<.1) return;
    moveResize(g,step);saveWidths();measureAdvancedLayout();
  }
});
new ResizeObserver(([entry])=>{
  if(entry.contentRect.width!==lastViewportWidth) {
    lastViewportWidth=entry.contentRect.width;
    if(!resizeGesture) { arrangeRows(); notifyHeight(); }
  }
}).observe(viewportBox);
