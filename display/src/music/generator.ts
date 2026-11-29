import type { Mood, Music } from "./music.ts";

interface Chord {
  root: number;
  pad: readonly number[];
}

/** MIDI notes: Am9, Fmaj7, Cadd9, Gsus4. Minor at the start, lifting toward the open suspended end. */
const CHORDS: readonly Chord[] = [
  { root: 45, pad: [57, 60, 64, 71] },
  { root: 41, pad: [53, 57, 60, 64] },
  { root: 48, pad: [55, 60, 62, 64] },
  { root: 43, pad: [55, 60, 62, 67] },
];
/** A major add9 over the A drone: the minor home turned bright. */
const SWELL = [57, 61, 64, 69, 71, 76];

const CHORD_SECONDS = 11;
const CALM_STEP = 0.6;
const TENSION_STEP = 0.2;
/** Timers in a tab behind other windows may fire only once a second, so notes are booked this far ahead. */
const LOOKAHEAD = 1.6;
const TICK_MS = 250;

interface BusMix {
  pads: number;
  calm: number;
  tension: number;
}

const MIX: Record<Mood, BusMix> = {
  calm: { pads: 1, calm: 1, tension: 0 },
  tension: { pads: 0.7, calm: 0, tension: 1 },
};
/** Seconds for a mood change to cover about two thirds of the way: quicker into a burn than back out of it. */
const FADE: Record<Mood, number> = { calm: 3, tension: 1.4 };

const hz = (note: number) => 440 * 2 ** ((note - 69) / 12);

function seeded(seed: number): () => number {
  let state = seed >>> 0;
  return () => {
    state = (state + 0x6d2b79f5) >>> 0;
    let t = state;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function noiseBuffer(context: BaseAudioContext, seconds: number, random: () => number, shape: (i: number, length: number) => number): AudioBuffer {
  const length = Math.floor(context.sampleRate * seconds);
  const buffer = context.createBuffer(2, length, context.sampleRate);
  for (let channel = 0; channel < 2; channel++) {
    const data = buffer.getChannelData(channel);
    let smooth = 0;
    for (let i = 0; i < length; i++) {
      smooth += 0.4 * (random() * 2 - 1 - smooth);
      data[i] = smooth * shape(i, length);
    }
  }
  return buffer;
}

/** The whole piece, booked ahead on the audio clock. */
function compose(context: BaseAudioContext, output: AudioNode, seed: number) {
  const random = seeded(seed);
  const now = () => context.currentTime;

  const reverb = context.createConvolver();
  reverb.buffer = noiseBuffer(context, 5, random, (i, length) => (1 - i / length) ** 3);
  const reverbOut = context.createGain();
  reverbOut.gain.value = 0.55;
  reverb.connect(reverbOut).connect(output);

  const delay = context.createDelay(2);
  delay.delayTime.value = CALM_STEP * 0.75;
  const feedback = context.createGain();
  feedback.gain.value = 0.38;
  const darken = context.createBiquadFilter();
  darken.frequency.value = 2400;
  delay.connect(darken).connect(feedback).connect(delay);
  const delayOut = context.createGain();
  delayOut.gain.value = 0.45;
  darken.connect(delayOut);
  delayOut.connect(output);
  delayOut.connect(reverb);

  function bus(dry: number, reverbSend: number, delaySend: number): GainNode {
    const gain = context.createGain();
    const sends: [AudioNode, number][] = [
      [output, dry],
      [reverb, reverbSend],
      [delay, delaySend],
    ];
    for (const [target, level] of sends) {
      if (level > 0) {
        const send = context.createGain();
        send.gain.value = level;
        gain.connect(send).connect(target);
      }
    }
    return gain;
  }

  const buses = { pads: bus(0.7, 0.6, 0), drone: bus(0.8, 0.5, 0), calm: bus(0.5, 0.5, 0.7), tension: bus(0.8, 0.35, 0.3), texture: bus(0.3, 1, 0), swell: bus(0.5, 0.9, 0.2) };
  buses.tension.gain.value = 0;

  function lfo(rate: number, depth: number, target: AudioParam): void {
    const osc = context.createOscillator();
    osc.frequency.value = rate;
    const amount = context.createGain();
    amount.gain.value = depth;
    osc.connect(amount).connect(target);
    osc.start();
  }

  for (const [note, wave, level] of [
    [33, "sine", 0.22],
    [45, "triangle", 0.05],
    [52, "sine", 0.03],
  ] as const) {
    const osc = context.createOscillator();
    osc.type = wave;
    osc.frequency.value = hz(note);
    const gain = context.createGain();
    gain.gain.value = level;
    lfo(0.05 + random() * 0.04, level * 0.4, gain.gain);
    osc.connect(gain).connect(buses.drone);
    osc.start();
  }

  const hiss = context.createBufferSource();
  hiss.buffer = noiseBuffer(context, 4, random, () => 1);
  hiss.loop = true;
  const band = context.createBiquadFilter();
  band.type = "bandpass";
  band.frequency.value = 1100;
  band.Q.value = 0.8;
  lfo(0.03, 600, band.frequency);
  const hissLevel = context.createGain();
  hissLevel.gain.value = 0.05;
  hiss.connect(band).connect(hissLevel).connect(buses.texture);
  hiss.start();

  function pad(note: number, at: number, seconds: number): void {
    const filter = context.createBiquadFilter();
    filter.frequency.value = 650 + random() * 450;
    filter.Q.value = 0.6;
    const env = context.createGain();
    env.gain.setValueAtTime(0, at);
    env.gain.linearRampToValueAtTime(0.045, at + 4);
    env.gain.setValueAtTime(0.045, at + seconds);
    env.gain.linearRampToValueAtTime(0, at + seconds + 5);
    filter.connect(env).connect(buses.pads);
    for (const cents of [-7, 6]) {
      const osc = context.createOscillator();
      osc.type = "sawtooth";
      osc.frequency.value = hz(note);
      osc.detune.value = cents;
      osc.connect(filter);
      osc.start(at);
      osc.stop(at + seconds + 5.1);
    }
  }

  function pluck(note: number, at: number, decay: number, level: number, wave: OscillatorType, target: AudioNode, cutoff = 4000): void {
    const osc = context.createOscillator();
    osc.type = wave;
    osc.frequency.value = hz(note);
    const filter = context.createBiquadFilter();
    filter.frequency.value = cutoff;
    const env = context.createGain();
    env.gain.setValueAtTime(0.0001, at);
    env.gain.exponentialRampToValueAtTime(level, at + 0.012);
    env.gain.exponentialRampToValueAtTime(0.0001, at + decay);
    osc.connect(filter).connect(env).connect(target);
    osc.start(at);
    osc.stop(at + decay + 0.05);
  }

  const start = now() + 0.1;
  const chordAt = (time: number) => CHORDS[Math.floor((time - start) / CHORD_SECONDS) % CHORDS.length]!;
  let nextChord = start;
  let nextCalm = start + 2;
  let nextTension = start;
  let calmIndex = 0;
  let tensionStep = 0;
  const OSTINATO = [0, 1, 2, 3, 2, 1, 3, 2];

  /** Book every note that starts before `until`. Safe to call as often as wanted. */
  function schedule(until: number): void {
    for (; nextChord < until; nextChord += CHORD_SECONDS) {
      for (const note of chordAt(nextChord).pad) {
        pad(note, nextChord, CHORD_SECONDS);
      }
    }
    for (; nextCalm < until; nextCalm += CALM_STEP) {
      if (random() < 0.45) {
        const tones = chordAt(nextCalm).pad;
        calmIndex = Math.max(0, Math.min(tones.length * 2 - 1, calmIndex + Math.round(random() * 4 - 2)));
        const note = tones[calmIndex % tones.length]! + 12 * (1 + Math.floor(calmIndex / tones.length));
        pluck(note, nextCalm, 2.4, 0.07, "triangle", buses.calm);
      }
    }
    for (; nextTension < until; nextTension += TENSION_STEP, tensionStep++) {
      const chord = chordAt(nextTension);
      if (tensionStep % 2 === 0) {
        const accent = tensionStep % 8 === 0;
        pluck(chord.root - 12, nextTension, accent ? 0.5 : 0.32, accent ? 0.5 : 0.32, "sawtooth", buses.tension, 240);
        pluck(chord.root - 12, nextTension, 0.4, 0.35, "sine", buses.tension);
      }
      if (random() < 0.8) {
        const note = chord.pad[OSTINATO[tensionStep % OSTINATO.length]!]! + 12;
        pluck(note, nextTension, 0.45, 0.05, "triangle", buses.tension, 2500);
      }
    }
  }

  return {
    schedule,
    setMood(mood: Mood): void {
      for (const name of ["pads", "calm", "tension"] as const) {
        buses[name].gain.setTargetAtTime(MIX[mood][name], now(), FADE[mood]);
      }
    },
    swell(): void {
      const at = now();
      const filter = context.createBiquadFilter();
      filter.frequency.setValueAtTime(350, at);
      filter.frequency.exponentialRampToValueAtTime(3200, at + 1.6);
      filter.frequency.exponentialRampToValueAtTime(600, at + 6);
      const env = context.createGain();
      env.gain.setValueAtTime(0, at);
      env.gain.linearRampToValueAtTime(0.06, at + 1.6);
      env.gain.setTargetAtTime(0, at + 2, 1.3);
      filter.connect(env).connect(buses.swell);
      for (const note of SWELL) {
        for (const wave of ["sawtooth", "sine"] as const) {
          const osc = context.createOscillator();
          osc.type = wave;
          osc.frequency.value = hz(note);
          osc.detune.value = (random() - 0.5) * 10;
          osc.connect(filter);
          osc.start(at);
          osc.stop(at + 9);
        }
      }
    },
  };
}

/** The live player: the generator above on a real AudioContext, opened on the first play. */
export function createGenerativeMusic(makeContext: () => AudioContext = () => new AudioContext()): Music {
  let context: AudioContext | null = null;
  let piece: ReturnType<typeof compose> | null = null;
  let fade: GainNode | null = null;
  let master: GainNode | null = null;
  let analyser: AnalyserNode | null = null;
  let timer: ReturnType<typeof setInterval> | null = null;
  let quiet: ReturnType<typeof setTimeout> | null = null;
  let mood: Mood = "calm";
  let volume = 0.5;
  const samples = new Float32Array(2048);

  const gainOf = (value: number) => value * value * 0.9;

  function open(): AudioContext {
    const opened = makeContext();
    analyser = opened.createAnalyser();
    analyser.fftSize = samples.length;
    const limiter = opened.createDynamicsCompressor();
    limiter.threshold.value = -12;
    limiter.ratio.value = 6;
    master = opened.createGain();
    master.gain.value = gainOf(volume);
    fade = opened.createGain();
    fade.gain.value = 0;
    fade.connect(limiter).connect(master).connect(analyser).connect(opened.destination);
    piece = compose(opened, fade, Date.now() % 100000);
    piece.setMood(mood);
    return opened;
  }

  return {
    play() {
      try {
        context ??= open();
        void context.resume();
        if (quiet !== null) {
          clearTimeout(quiet);
          quiet = null;
        }
        fade!.gain.setTargetAtTime(1, context.currentTime, 1.5);
        if (timer === null) {
          const tick = () => piece!.schedule(context!.currentTime + LOOKAHEAD);
          tick();
          timer = setInterval(tick, TICK_MS);
        }
      } catch {
        return;
      }
    },
    stop() {
      if (!context || timer === null) {
        return;
      }
      fade!.gain.setTargetAtTime(0, context.currentTime, 0.6);
      if (quiet === null) {
        quiet = setTimeout(() => {
          clearInterval(timer!);
          timer = null;
          quiet = null;
          void context!.suspend();
        }, 3500);
      }
    },
    setMood(next) {
      if (next !== mood) {
        mood = next;
        piece?.setMood(mood);
      }
    },
    swell() {
      if (timer !== null && quiet === null) {
        piece!.swell();
      }
    },
    setVolume(next) {
      volume = next;
      if (context) {
        master!.gain.setTargetAtTime(gainOf(volume), context.currentTime, 0.08);
      }
    },
    level() {
      if (!analyser || timer === null) {
        return 0;
      }
      analyser.getFloatTimeDomainData(samples);
      let sum = 0;
      for (const sample of samples) {
        sum += sample * sample;
      }
      return Math.min(1, Math.sqrt(sum / samples.length) * 4);
    },
  };
}
