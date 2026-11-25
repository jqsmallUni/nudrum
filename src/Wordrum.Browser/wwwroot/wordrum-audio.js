// Web Audio for Wordrum's browser head: decoding (decodeAudioData) and playback, whose clock is the
// AudioContext's currentTime. Imported by Program.cs as the "wordrum-audio" module.

let context = null;
const decoded = new Map();
let nextId = 1;

let buffer = null;
let source = null;
let startedAt = 0;      // context time when playback started
let startOffset = 0;    // song position when playback started
let pausedAt = 0;       // song position while paused

function audioContext() {
    if (!context) context = new AudioContext();
    return context;
}

function asBytes(data) {
    return data instanceof Uint8Array ? data : Uint8Array.from(data);
}

// ---------- Decoding ----------

export async function decode(data) {
    const bytes = asBytes(data);
    const copy = bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength);
    const audio = await audioContext().decodeAudioData(copy);
    const id = nextId++;
    decoded.set(id, audio);
    return id;
}

// [sampleRate, channels, frames]
export function info(id) {
    const audio = decoded.get(id);
    return [audio.sampleRate, audio.numberOfChannels, audio.length];
}

// The samples interleaved as little-endian float32 bytes. Frees the decoded buffer.
export function interleaved(id) {
    const audio = decoded.get(id);
    decoded.delete(id);
    const channels = audio.numberOfChannels, frames = audio.length;
    const out = new Float32Array(frames * channels);
    for (let c = 0; c < channels; c++) {
        const data = audio.getChannelData(c);
        for (let i = 0; i < frames; i++) out[i * channels + c] = data[i];
    }
    return new Uint8Array(out.buffer);
}

// ---------- Playback ----------

export function load(data, channels, sampleRate) {
    stop();
    pausedAt = 0;
    if (channels <= 0) { buffer = null; return; }
    const bytes = asBytes(data);
    const samples = new Float32Array(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength));
    const frames = samples.length / channels;
    buffer = audioContext().createBuffer(channels, frames, sampleRate);
    for (let c = 0; c < channels; c++) {
        const channel = buffer.getChannelData(c);
        for (let i = 0; i < frames; i++) channel[i] = samples[i * channels + c];
    }
}

function stop() {
    if (source) {
        source.onended = null;
        try { source.stop(); } catch { }
        source.disconnect();
        source = null;
    }
}

export function play(offset) {
    if (!buffer) return;
    const ctx = audioContext();
    if (ctx.state === "suspended") ctx.resume();
    stop();
    source = ctx.createBufferSource();
    source.buffer = buffer;
    source.connect(ctx.destination);
    startOffset = Math.max(0, Math.min(offset, buffer.duration));
    startedAt = ctx.currentTime;
    source.onended = () => { pausedAt = buffer ? buffer.duration : 0; source = null; };
    source.start(0, startOffset);
}

export function pause() {
    pausedAt = position();
    stop();
    return pausedAt;
}

export function isPlaying() {
    return source !== null;
}

export function position() {
    if (!source) return pausedAt;
    const p = startOffset + (audioContext().currentTime - startedAt);
    return buffer ? Math.min(p, buffer.duration) : p;
}

export function seek(seconds) {
    if (source) play(seconds);
    else pausedAt = seconds;
}
