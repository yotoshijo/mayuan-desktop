(() => {
  "use strict";
  const scene = globalThis.MayuanDeskScene;
  const loadImage = src => {
    const image = new Image();
    image.src = "art/" + src;
    return image.decode().then(() => image);
  };
  const centered = width => (Math.random() - .5) * width;

  // The Return emitter uses Unity's Box Edge shape. Sample the twelve edges by length.
  function boxEdge(box) {
    let pick = Math.random() * (box[0] + box[1] + box[2]);
    const free = pick < box[0] ? 0 : pick < box[0] + box[1] ? 1 : 2;
    return box.map((length, i) => i === free ? centered(length) : (Math.random() < .5 ? -.5 : .5) * length);
  }

  function burst(key, time) {
    const fx = key.enter ? scene.effects.enter : scene.effects.ordinary;
    const particles = Array.from({length:fx.count}, () => {
      const [x,y,z] = key.enter ? boxEdge(fx.box) : fx.box.map(centered);
      const cos = centered(2), angle = Math.random() * Math.PI * 2;
      const radial = Math.sqrt(1 - cos*cos);
      const vx = radial*Math.cos(angle)*fx.spread;
      const vy = (1-fx.spread) + cos*fx.spread;
      const vz = radial*Math.sin(angle)*fx.spread;
      const unit = Math.hypot(vx,vy,vz);
      return {x:key.x + x, y:key.y - key.fxY - fx.offsetY - y, z,
              vx:vx/unit, vy:vy/unit, vz:vz/unit, size:fx.size[0] + Math.random()*(fx.size[1]-fx.size[0])};
    });
    return {key,fx,time,particles};
  }

  function drawBurst(ctx, group, now) {
    const {key,fx,particles,time} = group;
    const age = Math.max(0, (now-time)/1000);
    const t = age*1000/fx.life;
    if (t >= 1) return;
    // Both game size curves have tangents 0 and -2, yielding 1 - t².
    const scale = 1 - t*t;
    const travel = fx.speed * age * (key.enter ? 1 : 1 - t*t/3);
    ctx.fillStyle = "rgb(" + fx.rgb.join(",") + ")";
    ctx.globalAlpha = key.enter ? fx.alpha * .792 * (1-t) : fx.alpha;
    for (const p of particles) {
      const zoom = 470/(470 + p.z + travel*p.vz);
      const x = scene.width/2 + (p.x - scene.width/2 + travel*p.vx)*zoom;
      const y = scene.height/2 + (p.y - scene.height/2 - travel*p.vy + .5*fx.gravity*age*age)*zoom;
      const side = Math.round(p.size*scale*zoom);
      if (side) ctx.fillRect(Math.round(x-side/2),Math.round(y-side/2),side,side);
    }
    ctx.globalAlpha = 1;
  }

  class Keyboard {
    constructor(canvas) {
      this.ctx = canvas.getContext("2d");
      // Only the keyboard strip repaints. The full room and WebView stay stationary.
      const box = {x:224,y:449,w:565,h:96};
      this.box = box;
      canvas.width = box.w;
      canvas.height = box.h;
      for (const [name,frame] of [["board",[0,0,scene.width,scene.height]],["shelf",scene.shelf]]) {
        const [x,y,w,h]=frame;
        for (const [axis,value] of Object.entries({x:(box.x-x)/w,y:(box.y-y)/h,w:box.w/w,h:box.h/h})) {
          canvas.style.setProperty("--"+name+"-"+axis, (value*100)+"%");
        }
      }
      this.ctx.imageSmoothingEnabled = false;
      this.states = scene.keys.map(() => ({sources:new Set(), until:0}));
      this.orders = [...new Set(scene.keys.flatMap(k => [k.order,k.fxOrder]))].sort((a,b) => a-b);
      this.effects = [];
      this.reduceMotion = matchMedia("(prefers-reduced-motion: reduce)");
      this.history = Array(36).fill(0);
      this.hits = [];
      this.meter = document.createElement("canvas");
      this.meter.width=77; this.meter.height=91;
      this.meterCtx = this.meter.getContext("2d");
      this.meterCtx.imageSmoothingEnabled = false;
      this.frame = 0;
      this.ready = Promise.all([loadImage("keys-atlas.png"),loadImage("meter.png")]).then(([atlas,meter]) => {
        this.atlas = atlas; this.meterGrid = meter;
        this.drawMeter(0); this.paint(performance.now());
      });
      document.addEventListener("visibilitychange", () => {
        if (document.hidden) this.clear();
        else this.requestFrame();
      });
    }

    attachPointer(canvas, sound) {
      const held = new Map();
      const hit = e => {
        const r = canvas.getBoundingClientRect();
        const x = this.box.x + (e.clientX-r.left)*this.box.w/r.width;
        const y = this.box.y + (e.clientY-r.top)*this.box.h/r.height;
        for (let i=scene.keys.length-1; i>=0; i--) {
          const k=scene.keys[i], h=k.up;
          if (y < k.y-h || y >= k.y) continue;
          const fromTop = (y-k.y+h)/h;
          const left = k.x-k.w/2 + (k.enter ? 16*fromTop : 3*(1-fromTop));
          const right = k.x+k.w/2 - (k.enter ? 16*(1-fromTop) : 3*(1-fromTop));
          if (x >= left && x < right) return i;
        }
        return -1;
      };
      canvas.addEventListener("pointermove",e => {
        canvas.style.cursor = hit(e) >= 0 ? "pointer" : "";
      });
      canvas.addEventListener("pointerdown",e => {
        if (e.button !== 0) return;
        const slot = hit(e);
        if (slot < 0) return;
        e.preventDefault();
        const code = MayuanKeyCodes[slot];
        held.set(e.pointerId,code);
        canvas.setPointerCapture(e.pointerId);
        sound.down(code,"pointer-"+e.pointerId);
      });
      const release = e => {
        const code = held.get(e.pointerId);
        if (!code) return;
        held.delete(e.pointerId);
        sound.up(code,"pointer-"+e.pointerId);
      };
      for (const type of ["pointerup","pointercancel","lostpointercapture"]) canvas.addEventListener(type,release);
    }

    change(slot, down, source) {
      const state = this.states[slot];
      if (!state || typeof down !== "boolean") return;
      if (down) {
        const alreadyDown = state.sources.size > 0;
        state.sources.add(source);
        if (alreadyDown) return;
        const now = performance.now();
        state.until = now + 32;
        if (!this.reduceMotion.matches) this.effects.push(burst(scene.keys[slot],now));
        this.hits.push(now);
        if (!this.tickTimer) this.tickMeter();
      } else if (!state.sources.delete(source)) return;
      this.requestFrame();
    }

    clear(source) {
      for (const s of this.states) {
        if (source === undefined) s.sources.clear();
        else s.sources.delete(source);
        if (!s.sources.size) s.until = 0;
      }
      if (source === undefined) {
        this.effects = []; this.hits = []; this.history.fill(0);
        clearTimeout(this.tickTimer); this.tickTimer = 0;
        if (this.meterGrid) this.drawMeter(0);
      }
      this.requestFrame();
    }

    tickMeter() {
      // The game's grid advances one column every 0.2 s. Only the local rate is retained.
      const cutoff = performance.now() - 2000;
      this.hits = this.hits.filter(time => time >= cutoff);
      const rate = this.hits.length * 30;
      this.history.shift(); this.history.push(rate);
      if (this.meterGrid) this.drawMeter(rate);
      this.requestFrame();
      this.tickTimer = this.history.some(Boolean) ? setTimeout(() => this.tickMeter(),200) : 0;
    }

    drawMeter(rate) {
      const ctx = this.meterCtx;
      ctx.drawImage(this.meterGrid,0,0);
      ctx.fillStyle = "#bbd29c"; ctx.font = "10px Mayuan, monospace";
      ctx.fillText("KPM " + rate,4,11);
      ctx.fillStyle = "#adca94";
      let prev = 69;
      this.history.forEach((v,i) => {
        const y = 91 - Math.min(85,22 + v*.04);
        ctx.fillRect(2+i*2,Math.round(Math.min(prev,y)),2,Math.max(4,Math.round(Math.abs(y-prev))));
        prev = y;
      });
    }

    placeMeter() {
      // Project each scan line onto the tilted DOS screen recessed in the keyboard base.
      const [left,top,width,height] = scene.meter;
      for (let i=0; i<height; i++) {
        const v=i/(height-1);
        const x=Math.round(left-17*v), w=Math.round(width+6*v);
        const y=Math.floor(v*(this.meter.height-1));
        this.ctx.drawImage(this.meter,0,y,this.meter.width,1,x,top+i,w,1);
      }
    }

    requestFrame() {
      if (!this.frame && this.atlas && !document.hidden) this.frame = requestAnimationFrame(now => this.paint(now));
    }

    paint(now) {
      this.frame = 0;
      const ctx = this.ctx, box = this.box;
      ctx.setTransform(1,0,0,1,0,0); ctx.clearRect(0,0,box.w,box.h);
      ctx.translate(-box.x,-box.y);
      this.placeMeter();
      this.effects = this.effects.filter(e => now-e.time < e.fx.life);
      let shortTap = false;
      for (const order of this.orders) {
        scene.keys.forEach((key,slot) => {
          if (key.order !== order) return;
          const state = this.states[slot];
          const down = state.sources.size > 0 || now < state.until;
          if (down && !state.sources.size) shortTap = true;
          const height = down ? key.down : key.up;
          ctx.drawImage(this.atlas,down ? scene.stride : 0,key.atlasY,key.w,height,
                        Math.round(key.x-key.w/2),key.y-height,key.w,height);
        });
        for (const group of this.effects) if (group.key.fxOrder === order) drawBurst(ctx,group,now);
      }
      if (this.effects.length || shortTap) this.requestFrame();
    }
  }
  globalThis.MayuanKeyboard = Keyboard;
})();
