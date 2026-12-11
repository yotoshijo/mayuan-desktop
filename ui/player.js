(() => {
  "use strict";
  const el = id => document.getElementById(id);
  const tracks = globalThis.MayuanTracks || [];
  const audio = el("bgm");
  const panel = el("music-panel");
  const storageKey = "mayuan.music";
  let saved = {};
  try { saved = JSON.parse(localStorage.getItem(storageKey)) || {}; } catch {}
  const preferred = tracks.findIndex(t => t.id === saved.track);
  let selected = preferred >= 0 ? preferred : Math.max(0,tracks.findIndex(t => t.title === "Typing in the Room"));
  let volume = Number.isFinite(saved.volume) ? Math.max(0,Math.min(1,saved.volume)) : .25;
  let muted = saved.muted === true;
  let repeat = saved.repeat === true;
  let loaded = -1, playRequest = 0;
  let autoplayTried = false, gestureArmed = false;
  function save() {
    try { localStorage.setItem(storageKey,JSON.stringify({track:tracks[selected]?.id,volume,muted,repeat})); } catch {}
  }
  function clock(seconds) {
    const n=Math.max(0,Math.floor(seconds || 0));
    return Math.floor(n/60) + ":" + String(n%60).padStart(2,"0");
  }
  function updateTime() {
    el("track-time").textContent=clock(loaded===selected ? audio.currentTime : 0) + " / " + clock(tracks[selected]?.seconds);
  }
  function notice(text) {
    el("music-notice").textContent=text;
    el("music-notice").hidden=!text;
  }
  function playback() {
    const playing=!audio.paused && !audio.ended && !audio.error;
    el("track-play").textContent=playing?"暂停":"播放";
    el("track-play").setAttribute("aria-label",playing?"暂停音乐":"播放音乐");
    panel.classList.toggle("playing",playing);
    el("music-open").title=playing ? "正在播放 " + tracks[selected].title : "音乐与键音";
  }
  function mix() {
    audio.volume=volume;audio.muted=muted;audio.loop=repeat;
    el("bgm-volume").value=Math.round(volume*100);
    el("bgm-value").textContent=Math.round(volume*100)+"%";
    el("bgm-mute").setAttribute("aria-pressed",String(muted));
    el("bgm-mute").textContent=muted?"恢复":"静音";
    el("bgm-mute").setAttribute("aria-label",muted?"恢复音乐声音":"音乐静音");
    el("track-loop").setAttribute("aria-pressed",String(repeat));
    el("track-loop").textContent=repeat?"单曲循环":"顺序播放";
  }
  function showTrack() {
    el("track-title").textContent=tracks[selected]?.title || "暂无曲目";
    [...el("track-list").children].forEach((row,i)=>row.setAttribute("aria-current",String(i===selected)));
    el("track-list").querySelector('[aria-current="true"]')?.scrollIntoView({block:"nearest"});
    updateTime();playback();
  }
  async function play(index, quiet) {
    if (!tracks.length) return;
    const request=++playRequest;
    selected=(index+tracks.length)%tracks.length;
    if (loaded!==selected || audio.error) {
      audio.src="music/"+encodeURIComponent(tracks[selected].file);
      loaded=selected;
    }
    notice("");showTrack();save();
    try { await audio.play(); } catch (e) {
      if (request!==playRequest || e.name==="AbortError") return;
      if (e.name==="NotAllowedError") {
        if (quiet) { armGesture(); return; }
        notice("再点一次播放即可开始。");
      } else if (!quiet) {
        notice("这首曲目无法播放，请检查压缩包是否已完整解压。");
      }
    }
    if (request===playRequest) playback();
  }
  // 启动即播放 BGM。桌面程序通过 --autoplay-policy=no-user-gesture-required 放行；
  // 直接用浏览器打开 index.html 被拦截时，退化成第一次点击或按键后再开始。
  function armGesture() {
    if (gestureArmed) return;
    gestureArmed = true;
    const kick = () => {
      document.removeEventListener("pointerdown",kick,true);
      document.removeEventListener("keydown",kick,true);
      gestureArmed = false;
      play(selected,true);
    };
    document.addEventListener("pointerdown",kick,true);
    document.addEventListener("keydown",kick,true);
  }
  function autoplay() {
    if (autoplayTried || !tracks.length) return;
    autoplayTried = true;
    play(selected,true);
  }
  tracks.forEach((t,i)=>{
    const row=document.createElement("button");row.type="button";
    for(const label of [String(i+1).padStart(2,"0"),t.title,clock(t.seconds)]) {
      const cell=document.createElement("span");cell.textContent=label;row.append(cell);
    }
    row.setAttribute("aria-label","播放 "+t.title);
    row.addEventListener("click",()=>play(i));el("track-list").append(row);
  });
  el("track-count").textContent=tracks.length+" 首";
  for (const id of ["track-play","track-prev","track-next","track-loop"]) el(id).disabled=!tracks.length;
  if(!tracks.length) notice("请完整解压程序包以载入游戏原声。");
  el("track-play").addEventListener("click",()=>{
    if(audio.paused || audio.ended) play(selected);
    else { ++playRequest;audio.pause(); }
  });
  el("track-prev").addEventListener("click",()=>play(selected-1));
  el("track-next").addEventListener("click",()=>play(selected+1));
  el("track-loop").addEventListener("click",()=>{repeat=!repeat;mix();save();});
  el("bgm-volume").addEventListener("input",e=>{
    volume=Number(e.target.value)/100;muted=volume===0;mix();save();
  });
  el("bgm-mute").addEventListener("click",()=>{
    muted=!muted;if(!muted && volume===0)volume=.25;mix();save();
  });
  audio.addEventListener("timeupdate",updateTime);
  audio.addEventListener("loadedmetadata",updateTime);
  for(const event of ["play","playing","pause"]) audio.addEventListener(event,playback);
  audio.addEventListener("ended",()=>{if(!repeat)play(selected+1);});
  audio.addEventListener("error",()=>{notice("音频未能载入，请检查程序旁的 ui/music 文件夹。");playback();});
  mix();showTrack();autoplay();
})();
