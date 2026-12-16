// Ravia.Audio.Web — Static CSP-safe AudioWorkletProcessor (zero Blob: URL).
// Accumulates interleaved Int16 or Float32 microphone PCM frames into fixed buffers.

class RaviaMicPcmProcessor extends AudioWorkletProcessor {
    constructor(options) {
        super();
        const opts = options?.processorOptions || {};
        this.channels = opts.channels === 2 ? 2 : 1;
        this.isFloat32 = opts.formatCode === 1;
        this.bufferFrames = Math.min(8192, Math.max(128, opts.bufferFrames || 1024));
        this.sampleCapacity = this.bufferFrames * this.channels;
        this.floatScratch = this.isFloat32 ? new Float32Array(this.sampleCapacity) : null;
        this.int16Scratch = this.isFloat32 ? null : new Int16Array(this.sampleCapacity);
        this.writeFrame = 0;
    }

    process(inputs) {
        const input = inputs && inputs[0];
        if (!input || input.length === 0) return true;
        const ch0 = input[0];
        if (!ch0 || ch0.length === 0) return true;
        const ch1 = this.channels === 2 && input.length > 1 ? input[1] : ch0;

        for (let i = 0; i < ch0.length; i++) {
            const base = this.writeFrame * this.channels;
            if (this.isFloat32) {
                this.floatScratch[base] = ch0[i];
                if (this.channels === 2) this.floatScratch[base + 1] = ch1[i];
            } else {
                const s0 = Math.max(-1, Math.min(1, ch0[i]));
                this.int16Scratch[base] = s0 < 0 ? (s0 * 32768) | 0 : (s0 * 32767) | 0;
                if (this.channels === 2) {
                    const s1 = Math.max(-1, Math.min(1, ch1[i]));
                    this.int16Scratch[base + 1] = s1 < 0 ? (s1 * 32768) | 0 : (s1 * 32767) | 0;
                }
            }

            this.writeFrame++;
            if (this.writeFrame >= this.bufferFrames) {
                const src = this.isFloat32 ? this.floatScratch : this.int16Scratch;
                const copy = new Uint8Array(src.byteLength);
                copy.set(new Uint8Array(src.buffer, src.byteOffset, src.byteLength));
                this.port.postMessage({ frames: this.bufferFrames, bytes: copy }, [copy.buffer]);
                this.writeFrame = 0;
            }
        }
        return true;
    }
}

registerProcessor('ravia-mic-pcm', RaviaMicPcmProcessor);
