(() => {
  "use strict";
  const el = id => document.getElementById(id);
  const desk = el("desk");
  const draft = el("draft");
  const bridge = window.chrome?.webview;
  const clientDraft = el("client-draft");
  const scene = globalThis.MayuanDeskScene;
  for (const name of ["monitor","clock"]) {
    scene[name].forEach((value,i) => {
      const axis = ["x","y","w","h"][i];
      desk.style.setProperty("--" + name + "-" + axis, (100*value/(i%2 ? scene.height : scene.width)) + "%");
    });
  }
  const talk = [
    {name:"小满", avatar:"friend", draft:"", messages:[[false,"雨停了，下楼吗？"],[true,"好，老地方见。"],[false,"我在楼下。"]]},
    {name:"阿禾", avatar:"studio", draft:"", messages:[[false,"新键盘好用吗？"]]},
    {name:"文件传输助手", avatar:"self", draft:"", messages:[]}
  ];
  const faces = {friend:"art/friend.png",studio:"art/studio.png",self:"art/self.png"};
  // 两个本机客户端共用同一条显示器、打字条和键音链路。
  const clients = {wechat:{name:"微信"},qq:{name:"QQ"}};
  let kind = "wechat";
  let current = 0;
  let live = false;
  let musicOpen = false, pendingDraft = 0, nextDraft = 0, mode = "standard";
  let padOpen=true,clientState="",clientComposing=false,lastClientIme=-Infinity;
  const padHint = () => "Enter 发给当前" + clients[kind].name + "会话 · Shift + Enter 换行";
  let boundDraft=false, enterHeld=false, submitted="";
  let draftTimer=0;
  let composing = false;
  let compositionEnded = -Infinity;
  let clockTimer;
  const post = message => bridge?.postMessage(message);

  function clock() {
    const date = new Date();
    const two = n => String(n).padStart(2,"0");
    const hhmm = two(date.getHours()) + ":" + two(date.getMinutes());
    el("clock").textContent = hhmm + ":" + two(date.getSeconds());
    el("tray-clock").textContent = live ? el("clock").textContent : hhmm;
    el("calendar").textContent = two(date.getMonth()+1) + "/" + two(date.getDate()) + " 周" + "日一二三四五六"[date.getDay()];
    el("clock").dateTime = date.toISOString();
    clearTimeout(clockTimer);
    clockTimer = setTimeout(clock, 1000 - Date.now() % 1000 + 3);
  }
  clock();
  document.addEventListener("visibilitychange", () => { if (!document.hidden) clock(); });
  window.addEventListener("pageshow", clock);
  window.addEventListener("focus", clock);

  const keyboard = new MayuanKeyboard(el("keyboard"));
  const sound = new MayuanKeySound((slot,down) => keyboard.change(slot,down,"desk"));
  keyboard.attachPointer(el("keyboard"),sound);
  sound.attach(node => !musicOpen && node === (live ? clientDraft : draft));
  let prefs = {volume:.74,muted:false};
  try {
    const saved = JSON.parse(localStorage.getItem("mayuan.sound") || "null");
    if (saved && Number.isFinite(saved.volume) && typeof saved.muted === "boolean") {
      prefs = {volume:Math.min(1,Math.max(0,saved.volume)),muted:saved.muted};
    }
  } catch {}
  function applyPrefs() {
    sound.settings(prefs.volume,prefs.muted);
    el("volume").value = Math.round(prefs.volume * 100);
    el("mute").setAttribute("aria-pressed",String(prefs.muted));
    el("mute").setAttribute("aria-label",prefs.muted ? "恢复键音" : "键音静音");
    el("mute").textContent = prefs.muted ? "恢复" : "静音";
    el("key-value").textContent = el("volume").value+"%";
    el("mute").title = prefs.muted ? "开启键音" : "静音";
    try { localStorage.setItem("mayuan.sound",JSON.stringify(prefs)); } catch {}
  }
  el("mute").addEventListener("click",() => { prefs.muted = !prefs.muted; if(!prefs.muted && !prefs.volume) prefs.volume=.74; applyPrefs(); });
  el("volume").addEventListener("input",e => {
    prefs.volume = Number(e.target.value)/100; prefs.muted = prefs.volume === 0; applyPrefs();
  });
  el("audition").addEventListener("click",() => {
    if (prefs.muted || prefs.volume === 0) { prefs.muted = false; prefs.volume ||= .74; applyPrefs(); }
    sound.preview();
  });
  applyPrefs();

  function renderMessage(own, text) {
    const row = document.createElement("div");
    row.className = "message" + (own ? " own" : "");
    const avatar = document.createElement("img");
    avatar.className = "avatar"; avatar.alt = own ? "我" : talk[current].name;
    avatar.src = faces[own ? "self" : talk[current].avatar];
    const bubble = document.createElement("div"); bubble.className = "bubble"; bubble.textContent = text;
    row.append(avatar,bubble); el("messages").append(row);
  }
  function scrollToEnd() { el("messages").scrollTop = el("messages").scrollHeight; }
  function select(next) {
    talk[current].draft = draft.value; current = next;
    el("who").textContent = talk[next].name;
    draft.value = talk[next].draft;
    el("messages").replaceChildren();
    for (const [own,text] of talk[next].messages) renderMessage(own,text);
    [...el("conversations").children].forEach((button,i) => button.setAttribute("aria-current",String(i===next)));
    scrollToEnd();
  }
  talk.forEach((chat,index) => {
    const button = document.createElement("button"); button.className = "contact"; button.type = "button";
    const icon = document.createElement("img"); icon.src = faces[chat.avatar]; icon.alt = "";
    const label = document.createElement("span"); label.textContent = chat.name;
    button.append(icon,label); button.addEventListener("click",()=>select(index)); el("conversations").append(button);
  });
  select(0);
  document.fonts.ready.then(scrollToEnd);
  draft.addEventListener("compositionstart",()=>{ composing=true; });
  draft.addEventListener("compositionend",()=>{ composing=false; compositionEnded=performance.now(); });
  function send() {
    if (live || composing || !draft.value.trim()) return;
    const text=draft.value;
    talk[current].messages.push([true,text]); talk[current].draft=""; draft.value="";
    renderMessage(true,text); scrollToEnd(); draft.focus();
  }
  draft.addEventListener("keydown",e=>{
    if (e.key!=="Enter" || e.shiftKey || e.ctrlKey || e.altKey || e.metaKey || e.isComposing || e.keyCode===229 || composing || performance.now()-compositionEnded<40) return;
    e.preventDefault(); if (!e.repeat) send();
  });
  el("compose").addEventListener("submit",e=>{e.preventDefault(); if (!composing && draft.value.trim()) { sound.pulse("Enter");send(); }});

  function setExpanded(expanded) {
    desk.classList.toggle("expanded",expanded);
    el("expand").setAttribute("aria-pressed",String(expanded));
    const label=expanded ? "回到电脑桌" : "放大聊天窗口";
    el("expand").setAttribute("aria-label",label); el("expand").title=label;
    requestAnimationFrame(reportBounds);
  }
  el("expand").addEventListener("click",()=>live ? leaveClient() : setExpanded(!desk.classList.contains("expanded")));

  function describe(state) {
    const name = clients[kind].name;
    const map = {
      ready:[name+"在桌内","可直接点击这里的"+name+"会话。"],
      loading:["正在接入"+name,"正在恢复"+name+"窗口…"],
      minimized:[name+"已收起","点击恢复当前"+name+"窗口。"],
      tray:[name+"正在后台","点击打开本机"+name+"，回到当前会话。"],
      closed:["等待"+name+"客户端","点击打开电脑"+name+"，登录后会自动接入。"],
      multiple:["请选择"+name+"主窗口","请把目标"+name+"留在桌面，其余窗口最小化。"],
      busy:[name+"已被另一个麻园使用","在另一个麻园窗口退出后，这里会自动接入。"],
      small:["聊天区暂不可见","请恢复麻园窗口。"],
      unavailable:["暂时无法放置"+name,"点击重新连接当前"+name+"窗口。"],
      browser:["需要桌面程序","打开「麻园桌面.exe」即可使用本机"+name+"。"]
    };
    return map[state] || ["正在查找"+name,"正在查找本机"+name+"主窗口…"];
  }
  function draftButton() {
    const button=el("client-transfer");
    button.textContent=pendingDraft?"发送中…":"发送";
    button.disabled=!bridge || clientState!=="ready" || !!pendingDraft || !clientDraft.value.trim();
  }
  function releaseDraft() {
    clearTimeout(draftTimer);
    draftTimer=0;
    pendingDraft=0;
    submitted="";
  }
  function bindDraft() {
    if(boundDraft || !clientDraft.value.trim() || clientState!=="ready")return;
    if(!reportBounds())return;
    post({type:"draft-start"});
    boundDraft=true;
  }
  function finishDraft(id,sent,message) {
    if(!pendingDraft || id!==pendingDraft)return;
    if(sent && clientDraft.value===submitted)clientDraft.value="";
    if(sent || !clientDraft.value.trim())boundDraft=false;
    releaseDraft();
    draftButton();
    el("client-note").textContent=message;
    if(sent)bindDraft();
    if(live && !musicOpen && padOpen && document.hasFocus())clientDraft.focus({preventScroll:true});
  }
  function dockLabel(next) {
    const name = clients[next].name;
    if (!live) return "进入" + name;
    if (musicOpen) return kind===next ? "回到" + name : "切到" + name;
    return kind===next ? "离开" + name : "切到" + name;
  }
  function reflectDock() {
    for (const next of ["wechat","qq"]) {
      el(next).querySelector("span").textContent = dockLabel(next);
      el(next).setAttribute("aria-pressed",String(live && kind===next));
    }
    el("client-open").textContent = "打开" + clients[kind].name;
    el("client-draft").placeholder = "麻园打字条 · Enter 发给" + clients[kind].name + "，Shift + Enter 换行";
  }
  function panels() {
    document.querySelector(".demo").hidden=live || musicOpen;
    el("client-panel").hidden=!live || musicOpen;
    el("music-panel").hidden=!musicOpen;
    el("window-title").textContent=musicOpen?"麻园音响":live?clients[kind].name:"微信";
    el("mode-label").textContent=musicOpen?"音乐与键音":live?"本机客户端":"本地试打";
    reflectDock();
    el("toggle-pad").hidden=!live || musicOpen;
    el("toggle-pad").setAttribute("aria-pressed",String(padOpen));
    el("typing-strip").hidden=!padOpen;
    el("client-note").hidden=!padOpen;
    if(live){
      el("expand").setAttribute("aria-label","回到电脑桌");el("expand").title="回到电脑桌";
    }
    el("music-open").setAttribute("aria-pressed",String(musicOpen));
    if(musicOpen) el("track-list").querySelector('[aria-current="true"]')?.scrollIntoView({block:"nearest"});
    reportBounds();
  }
  function showStatus(state) {
    const changed=state!==clientState;
    clientState=state;
    if(state==="ready" && changed && !pendingDraft){
      el("client-note").textContent=padHint();
      bindDraft();
    }
    const [head,hint]=describe(state);
    el("client-status").textContent=head;el("client-hint").textContent=hint;
    // Keep QQ's viewport at its final size while opening. Hiding the toolbar
    // only after attachment causes an extra, sometimes occluded GPU resize.
    document.querySelector(".client-tools").hidden=state==="ready" || (kind==="qq" && (state==="" || state==="loading"));
    el("client-open").textContent="打开"+clients[kind].name;
    el("client-open").disabled=!bridge || state==="busy";
    el("client-screen").disabled=!bridge || state==="busy";
    if(state!=="ready" && pendingDraft && !(kind==="qq" && state==="loading"))
      post({type:"draft-cancel"});
    draftButton();
  }
  function enterClient(next) {
    sound.clear();keyboard.clear();
    releaseDraft();
    kind=next;live=true;musicOpen=false;
    setExpanded(false);desk.classList.toggle("native-scene",true);boundDraft=false;enterHeld=false;
    el("client-note").textContent=padHint();
    showStatus(bridge?"":"browser");
    post({type:"client-connect",kind});
    panels();clock();
    requestAnimationFrame(reportBounds);
  }
  function leaveClient() {
    sound.clear();keyboard.clear();
    releaseDraft();
    live=false;musicOpen=false;
    setExpanded(false);desk.classList.toggle("native-scene",false);boundDraft=false;enterHeld=false;
    showStatus(bridge?"":"browser");
    // Close before reporting hidden bounds, so a delayed minimize cannot undo restore.
    post({type:"client-close"});
    panels();clock();
  }
  function dockAction(next) {
    if(live && musicOpen) { musicOpen=false; if(kind===next){panels();return;} }
    if(live && kind===next) { leaveClient(); return; }
    enterClient(next);
  }
  function toggleMusic() {
    sound.clear();keyboard.clear();musicOpen=!musicOpen;panels();
    if(pendingDraft)post({type:"draft-cancel"});
  }
  function reportBounds() {
    if(!bridge) return false;
    const b=el("client-screen").getBoundingClientRect();
    const visible=live && !musicOpen && !document.hidden && b.width>0 && b.height>0;
    post({type:"bounds",visible,
          x:b.left/innerWidth,y:b.top/innerHeight,w:b.width/innerWidth,h:b.height/innerHeight});
    return visible;
  }
  new ResizeObserver(reportBounds).observe(el("client-screen"));
  window.addEventListener("resize",reportBounds);
  document.addEventListener("visibilitychange",reportBounds);
  el("music-open").addEventListener("click",toggleMusic);
  el("radio").addEventListener("click",toggleMusic);
  el("wechat").addEventListener("click",()=>dockAction("wechat"));
  el("qq").addEventListener("click",()=>dockAction("qq"));
  function openClient() {
    post({type:"client-open"});
  }
  for(const id of ["client-screen","client-open"]) el(id).addEventListener("click",openClient);
  el("toggle-pad").addEventListener("click",()=>{
    padOpen=!padOpen;
    if(!padOpen && pendingDraft)post({type:"draft-cancel"});
    panels();if(padOpen)clientDraft.focus();
  });
  clientDraft.addEventListener("input",()=>{
    if(pendingDraft)return;
    if(!clientDraft.value.trim())boundDraft=false;
    else bindDraft();
    draftButton();
  });
  function sendDraft() {
    if(!bridge || !live || !padOpen || pendingDraft || clientState!=="ready" || !clientDraft.value.trim())return;
    const id=++nextDraft;
    submitted=clientDraft.value;
    pendingDraft=id;
    draftButton();
    const label=clients[kind].name;
    el("client-note").textContent="正在连接"+label+"输入框…";
    try {
      // Send current bounds first, even when WebView2 missed a visibility event.
      if(!reportBounds()){
        finishDraft(id,false,"请展开聊天窗口，文字留在打字条。");
        return;
      }
      draftTimer=setTimeout(()=>{
        if(id!==pendingDraft)return;
        finishDraft(id,false,label+" 响应超时，请核对输入框和消息记录。");
        post({type:"draft-cancel"});
      },9500);
      if(!boundDraft){
        post({type:"draft-start"});
        boundDraft=true;
      }
      post({type:"client-draft",text:submitted,id,kind,created:Date.now()});
    } catch {
      finishDraft(id,false,"打字条连接中断，请重新接入"+label+"。");
    }
  }
  el("client-transfer").addEventListener("click",sendDraft);
  clientDraft.addEventListener("compositionstart",()=>{clientComposing=true;enterHeld=false;});
  clientDraft.addEventListener("compositionend",()=>{clientComposing=false;enterHeld=false;lastClientIme=performance.now();});
  clientDraft.addEventListener("blur",()=>{enterHeld=false;});
  clientDraft.addEventListener("keydown",e=>{
    if(e.key!=="Enter" || e.shiftKey || e.ctrlKey || e.altKey || e.metaKey || e.isComposing ||
       e.keyCode===229)return;
    e.preventDefault();
    if(clientComposing || performance.now()-lastClientIme<45 || e.repeat || pendingDraft)return;
    enterHeld=true;
  });
  clientDraft.addEventListener("keyup",e=>{
    if(e.key!=="Enter" || !enterHeld)return;
    enterHeld=false;
    if(!e.isComposing && !e.shiftKey && !clientComposing && performance.now()-lastClientIme>=45)sendDraft();
  });

  const display=el("display-mode");
  let remembered={};
  try {remembered=JSON.parse(localStorage.getItem("mayuan.display")) || {};} catch {}
  const validMode=v=>["standard","borderless","fullscreen"].includes(v);
  function reflectMode(value,previous) {
    mode=validMode(value)?value:"standard";
    display.value=mode;
    desk.classList.toggle("custom-frame",!!bridge && mode!=="standard");
    el("window-actions").hidden=!bridge || mode==="standard";
    el("window-drag").hidden=mode!=="borderless";
    if(bridge) try{localStorage.setItem("mayuan.display",JSON.stringify({mode,previous}));}catch{}
    requestAnimationFrame(reportBounds);
  }
  async function browserMode(value) {
    try {
      if(value==="fullscreen" && !document.fullscreenElement) await document.documentElement.requestFullscreen();
      else if(value==="standard" && document.fullscreenElement) await document.exitFullscreen();
    } catch {}
    reflectMode(document.fullscreenElement?"fullscreen":"standard","standard");
  }
  display.addEventListener("change",()=>bridge?post({type:"display",mode:display.value}):browserMode(display.value));
  if(!bridge) {
    display.querySelector('[value="borderless"]').disabled=true;
    document.addEventListener("fullscreenchange",()=>reflectMode(document.fullscreenElement?"fullscreen":"standard","standard"));
  }
  function drag(e) {
    if(bridge && mode==="borderless" && e.button===0) {e.preventDefault();post({type:"move"});}
  }
  el("window-drag").addEventListener("pointerdown",drag);
  document.querySelector(".titlebar").addEventListener("pointerdown",e=>{if(!e.target.closest("button"))drag(e);});
  el("minimize").addEventListener("click",()=>post({type:"minimize"}));
  el("quit").addEventListener("click",()=>post({type:"quit"}));
  document.addEventListener("keydown",e=>{
    if(e.isComposing || e.keyCode===229) return;
    if(e.key==="F11") {
      e.preventDefault();if(!e.repeat) {if(bridge)post({type:"toggle-full"});else browserMode(mode==="fullscreen"?"standard":"fullscreen");}
    } else if(e.key==="Escape") {
      if(pendingDraft) {post({type:"draft-cancel"});return;}
      if(mode==="fullscreen") {if(bridge)post({type:"exit-full"});else browserMode("standard");}
      else if(musicOpen) toggleMusic();
      else if(desk.classList.contains("expanded")) setExpanded(false);
    }
  });
  bridge?.addEventListener("message",e=>{
    const m=e.data;
    if(m?.type==="display") reflectMode(m.mode,m.previous);
    if(!live)return;
    if(m?.type==="client-state" && (!m.kind || m.kind===kind)) showStatus(m.state);
    if(m?.type==="client-note") el("client-note").textContent=m.message;
    if(m?.type==="draft-done")finishDraft(m.id,m.sent,m.message);
  });
  panels();draftButton();
  if(bridge) post({type:"init",mode:validMode(remembered.mode)?remembered.mode:"standard",previous:remembered.previous});
})();
