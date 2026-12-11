(() => {
  "use strict";
  const bank = globalThis.MayuanKeyBank;
  if (!bank) return;

  function family(code) {
    if (code === "Enter" || code === "NumpadEnter") return "e";
    if (["Backspace", "Delete", "Space"].includes(code)) return "b";
    return "n";
  }

  class KeySound {
    constructor(onKey = () => {}) {
      this.onKey = onKey;
      this.volume = .74;
      this.muted = false;
      this.held = new Map();
      this.visualHolds = new Map();
      this.pulseTimers = new Set();
      this.bag = [];
      this.previewTimers = [];
      this.lastPhysical = -Infinity;
      this.lastImeEnd = -Infinity;
    }

    prime() {
      if (!this.ctx) {
        const Audio = window.AudioContext || window.webkitAudioContext;
        if (!Audio) return false;
        this.ctx = new Audio({latencyHint: "interactive"});
        this.output = this.ctx.createGain();
        this.output.gain.value = this.muted ? 0 : this.volume;
        this.output.connect(this.ctx.destination);
        const bytes = Uint8Array.from(atob(bank.pcm), c => c.charCodeAt(0));
        const pcm = new DataView(bytes.buffer);
        this.buffer = this.ctx.createBuffer(bank.channels, bytes.length / (bank.channels * 2), bank.rate);
        for (let c = 0; c < bank.channels; c++) {
          const channel = this.buffer.getChannelData(c);
          for (let i = 0; i < channel.length; i++) {
            channel[i] = pcm.getInt16((i * bank.channels + c) * 2, true) / 32768;
          }
        }
      }
      if (this.ctx.state !== "running" && !this.resuming) {
        this.resuming = this.ctx.resume().catch(() => {}).finally(() => { this.resuming = null; });
      }
      return true;
    }

    settings(volume, muted) {
      if (Number.isFinite(volume)) this.volume = Math.max(0, Math.min(1, volume));
      this.muted = Boolean(muted);
      if (this.output) this.output.gain.setTargetAtTime(this.muted ? 0 : this.volume, this.ctx.currentTime, .006);
    }

    sampleName(code) {
      const kind = family(code);
      if (kind !== "n") return kind;
      if (!this.bag.length) {
        const entries = Array.from({length: 10}, (_, i) => "n" + (i + 1));
        for (let i = entries.length - 1; i > 0; i--) {
          const j = Math.floor(Math.random() * (i + 1));
          [entries[i], entries[j]] = [entries[j], entries[i]];
        }
        if (entries[9] === this.lastName) [entries[0], entries[9]] = [entries[9], entries[0]];
        this.bag = entries;
      }
      this.lastName = this.bag.pop();
      return this.lastName;
    }

    play(name, action, at) {
      if (this.muted || this.volume === 0 || !this.prime()) return;
      const [start, frames] = bank.spans[name + action];
      const voice = this.ctx.createBufferSource();
      voice.buffer = this.buffer;
      voice.connect(this.output);
      voice.onended = () => voice.disconnect();
      voice.start(at ?? this.ctx.currentTime, start / bank.rate, frames / bank.rate);
      return voice;
    }

    visual(code, down, token) {
      const slot = MayuanKeyCodes.indexOf(code === "NumpadEnter" ? "Enter" : code);
      if (slot < 0) return;
      let tokens = this.visualHolds.get(slot);
      if (down) {
        if (!tokens) {
          tokens = new Set();
          this.visualHolds.set(slot,tokens);
          this.onKey(slot,true);
        }
        tokens.add(token);
      } else if (tokens?.delete(token) && !tokens.size) {
        this.visualHolds.delete(slot);
        this.onKey(slot,false);
      }
    }

    down(code, token=code) {
      if (this.held.has(token)) return;
      const name = this.sampleName(code);
      this.held.set(token, name);
      this.visual(code,true,token);
      this.play(name, "down");
    }

    up(code, token=code) {
      this.visual(code,false,token);
      const name = this.held.get(token);
      if (!name) return;
      this.held.delete(token);
      this.play(name, "up");
    }

    pulse(code) {
      const name = this.sampleName(code);
      this.play(name, "down");
      if (this.ctx) this.play(name, "up", this.ctx.currentTime + .067);
      const token = Symbol();
      this.visual(code,true,token);
      const timer = setTimeout(() => {
        this.pulseTimers.delete(timer);
        this.visual(code,false,token);
      },72);
      this.pulseTimers.add(timer);
    }

    preview() {
      this.clearPreview();
      if (!this.prime()) return;
      const notes = [
        [0,"KeyH"],[145,"KeyE"],[270,"KeyL"],[402,"KeyL"],[554,"KeyO"],
        [762,"Space"],[1050,"KeyM"],[1172,"KeyI"],[1305,"KeyK"],[1460,"KeyI"],[1830,"Enter"]
      ];
      for (const [delay, code] of notes) {
        this.previewTimers.push(setTimeout(() => this.pulse(code), delay));
      }
    }

    clearPreview() {
      this.previewTimers.forEach(clearTimeout);
      this.previewTimers = [];
    }

    clear() {
      this.clearPreview();
      this.pulseTimers.forEach(clearTimeout);
      this.pulseTimers.clear();
      for (const slot of this.visualHolds.keys()) this.onKey(slot,false);
      this.visualHolds.clear();
      this.held.clear();
      this.hardwareIme = false;
    }

    attach(accept) {
      const reset = () => this.clear();
      document.addEventListener("pointerdown", e => { if (accept(e.target)) this.prime(); }, true);
      document.addEventListener("keydown", e => {
        if (!accept(e.target)) return;
        const code = e.code;
        if (e.ctrlKey || e.metaKey || e.altKey || !/^(Key[A-Z]|Digit[0-9]|Numpad(?:[0-9]|Enter|Decimal|Add|Subtract|Multiply|Divide)|Backspace|Delete|Space|Enter|Minus|Equal|BracketLeft|BracketRight|Backslash|IntlBackslash|Semicolon|Quote|Backquote|Comma|Period|Slash|ShiftLeft|ShiftRight)$/.test(code)) {
          if (!e.repeat) this.visual(code,true,code);
          return;
        }
        this.lastPhysical = performance.now();
        if (e.isComposing || e.keyCode === 229) this.hardwareIme = true;
        if (!e.repeat) this.down(code);
      }, true);
      document.addEventListener("keyup", e => this.up(e.code), true);
      document.addEventListener("focusout", e => {
        if (accept(e.target) && !accept(e.relatedTarget)) reset();
      }, true);
      document.addEventListener("compositionstart", e => {
        if (accept(e.target)) this.hardwareIme = this.held.size > 0 || performance.now() - this.lastPhysical < 45;
      }, true);
      document.addEventListener("compositionend", e => {
        if (!accept(e.target)) return;
        this.hardwareIme = false;
        this.lastImeEnd = performance.now();
      }, true);
      // Most software keyboards expose editing events without a physical keydown/keyup.
      document.addEventListener("beforeinput", e => {
        if (!accept(e.target) || this.held.size || performance.now() - this.lastPhysical < 45) return;
        if ((e.isComposing && this.hardwareIme) || performance.now() - this.lastImeEnd < 40) return;
        const type = e.inputType;
        if (type === "deleteContentBackward" || type === "deleteContentForward") this.pulse("Backspace");
        else if (type === "insertLineBreak" || type === "insertParagraph") this.pulse("Enter");
        else if (type === "insertText" && e.data === " ") this.pulse("Space");
        else if (type === "insertText" || type === "insertCompositionText") this.pulse("SoftKey");
      }, true);
      window.addEventListener("blur", reset);
      document.addEventListener("visibilitychange", () => { if (document.hidden) reset(); });
    }
  }
  globalThis.MayuanKeySound = KeySound;
})();
