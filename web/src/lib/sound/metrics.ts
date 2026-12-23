/**
 * What the acceptance checks measure on an offline render (the same functions as the reference renderer that
 * produced the palette's numbers): BS.1770 momentary loudness, sample and true peak, active length, tail, spectral
 * centroid and band shares, DC, the first and last samples, and the onset step. Only the checks use this module
 * (scripts/sound-check.mjs and the dev-only report hook), so it never reaches the app's bundle.
 */
export const SR = 48000

export interface Metrics {
  lufsMmax: number
  peakDbfs: number
  truePeakDbfs: number
  rmsDbfs: number
  activeMs: number
  tailMs: number
  centroidHz: number
  above4kPct: number
  below250Pct: number
  dcRel: number
  firstSample: number
  lastSample: number
  startJumpRel: number
}

type Samples = ArrayLike<number>

const todb = (x: number) => (x <= 0 ? -Infinity : 20 * Math.log10(x))
const round = (x: number, digits: number) => Number(x.toFixed(digits))

/** ITU-R BS.1770 pre-filter and RLB weighting at 48 kHz. */
function kWeight(x: Float64Array): Float64Array {
  const stages = [
    [1.53512485958697, -2.69169618940638, 1.19839281085285, -1.69065929318241, 0.73248077421585],
    [1.0, -2.0, 1.0, -1.99004745483398, 0.99007225036621],
  ]
  let y = x
  for (const [b0, b1, b2, a1, a2] of stages) {
    const out = new Float64Array(y.length)
    let x1 = 0, x2 = 0, y1 = 0, y2 = 0
    for (let i = 0; i < y.length; i++) {
      const v = b0 * y[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
      x2 = x1
      x1 = y[i]
      y2 = y1
      y1 = v
      out[i] = v
    }
    y = out
  }
  return y
}

/** The loudest 400 ms momentary loudness (LUFS), in 10 ms hops, with 400 ms of silence on each side. */
export function momentaryMax(L: Samples, R: Samples): number {
  const pad = 0.4 * SR
  const pl = new Float64Array(L.length + 2 * pad)
  const pr = new Float64Array(R.length + 2 * pad)
  pl.set(L, pad)
  pr.set(R, pad)
  const kl = kWeight(pl)
  const kr = kWeight(pr)
  const W = 0.4 * SR
  const hop = 0.01 * SR
  // Running sum over the window instead of re-adding 19200 samples per hop.
  const energy = new Float64Array(kl.length + 1)
  for (let i = 0; i < kl.length; i++) energy[i + 1] = energy[i] + kl[i] * kl[i] + kr[i] * kr[i]
  let best = -Infinity
  for (let s = 0; s + W <= kl.length; s += hop) best = Math.max(best, -0.691 + 10 * Math.log10((energy[s + W] - energy[s]) / W + 1e-20))
  return best
}

/** The peak after 4x oversampling (windowed-sinc interpolation), as a true-peak meter reads it. */
export function truePeak(x: Samples): number {
  const TAPS = 16
  let peak = 0
  for (let i = 0; i < x.length; i++) {
    peak = Math.max(peak, Math.abs(x[i]))
    for (let phase = 1; phase < 4; phase++) {
      const frac = phase / 4
      let v = 0
      for (let k = -TAPS + 1; k <= TAPS; k++) {
        const j = i + k
        if (j < 0 || j >= x.length) continue
        const t = k - frac
        const sinc = Math.sin(Math.PI * t) / (Math.PI * t)
        const w = 0.5 + 0.5 * Math.cos((Math.PI * t) / TAPS)
        v += x[j] * sinc * w
      }
      peak = Math.max(peak, Math.abs(v))
    }
  }
  return peak
}

/** Magnitude spectrum of `x`, zero-padded to a power of two. */
export function spectrum(x: Samples): { mag: Float64Array; hz: number } {
  let n = 1
  while (n < x.length) n <<= 1
  const re = new Float64Array(n)
  const im = new Float64Array(n)
  for (let i = 0; i < x.length; i++) re[i] = x[i]
  for (let i = 1, j = 0; i < n; i++) {
    let bit = n >> 1
    for (; j & bit; bit >>= 1) j ^= bit
    j ^= bit
    if (i < j) {
      const t = re[i]
      re[i] = re[j]
      re[j] = t
    }
  }
  for (let len = 2; len <= n; len <<= 1) {
    const ang = (-2 * Math.PI) / len
    for (let i = 0; i < n; i += len) {
      for (let k = 0; k < len / 2; k++) {
        const wr = Math.cos(ang * k)
        const wi = Math.sin(ang * k)
        const a = i + k
        const b = a + len / 2
        const vr = re[b] * wr - im[b] * wi
        const vi = re[b] * wi + im[b] * wr
        re[b] = re[a] - vr
        im[b] = im[a] - vi
        re[a] += vr
        im[a] += vi
      }
    }
  }
  const mag = new Float64Array(n / 2)
  for (let i = 0; i < n / 2; i++) mag[i] = Math.hypot(re[i], im[i])
  return { mag, hz: SR / n }
}

/** The strongest frequency in `ms` milliseconds of `x` from `fromMs` (Hann window, parabolic interpolation). */
export function dominantHz(x: Samples, fromMs: number, ms = 40): number {
  const start = Math.round((fromMs / 1000) * SR)
  const len = Math.round((ms / 1000) * SR)
  const w = new Float64Array(8192)
  for (let i = 0; i < len && start + i < x.length; i++) w[i] = x[start + i] * (0.5 - 0.5 * Math.cos((2 * Math.PI * i) / (len - 1)))
  const { mag, hz } = spectrum(w)
  let best = 1
  for (let i = 2; i < mag.length - 1; i++) if (i * hz >= 100 && mag[i] > mag[best]) best = i
  const [a, b, c] = [mag[best - 1], mag[best], mag[best + 1]]
  const shift = (a - c) / (2 * (a - 2 * b + c) || 1)
  return (best + shift) * hz
}

export function metrics(L: Samples, R: Samples): Metrics {
  const N = L.length
  const mono = new Float64Array(N)
  let peak = 0
  let sum = 0
  for (let i = 0; i < N; i++) {
    mono[i] = (L[i] + R[i]) / 2
    peak = Math.max(peak, Math.abs(L[i]), Math.abs(R[i]))
    sum += mono[i]
  }
  // Active: from the first to the last 5 ms window within 40 dB of the loudest one.
  const w = 0.005 * SR
  const rms: number[] = []
  for (let s = 0; s + w <= N; s += w) {
    let e = 0
    for (let i = s; i < s + w; i++) e += mono[i] ** 2
    rms.push(Math.sqrt(e / w))
  }
  const top = Math.max(...rms)
  const floor = top * Math.pow(10, -40 / 20)
  const first = rms.findIndex((r) => r > floor)
  let last = rms.length - 1
  while (last > 0 && rms[last] <= floor) last--
  let lastNz = N - 1
  while (lastNz > 0 && Math.abs(mono[lastNz]) < 1e-9) lastNz--

  const { mag, hz } = spectrum(mono)
  let num = 0, den = 0, hi = 0, lo = 0, tot = 0
  for (let i = 1; i < mag.length; i++) {
    const f = i * hz
    const p = mag[i] ** 2
    if (f >= 20) {
      num += f * mag[i]
      den += mag[i]
    }
    tot += p
    if (f > 4000) hi += p
    if (f < 250) lo += p
  }
  let startJump = 0
  for (let i = 1; i < 48; i++) startJump = Math.max(startJump, Math.abs(mono[i] - mono[i - 1]))
  // The loudest active stretch's RMS: the level a listener would compare.
  let activeE = 0
  for (let s = first * w; s < (last + 1) * w; s++) activeE += mono[s] ** 2

  return {
    lufsMmax: round(momentaryMax(L, R), 1),
    peakDbfs: round(todb(peak), 1),
    truePeakDbfs: round(todb(Math.max(truePeak(L), truePeak(R))), 1),
    rmsDbfs: round(todb(Math.sqrt(activeE / Math.max(1, (last - first + 1) * w))), 1),
    activeMs: Math.round((last - first + 1) * 5),
    tailMs: Math.round((lastNz / SR) * 1000),
    centroidHz: Math.round(num / den),
    above4kPct: round((100 * hi) / tot, 2),
    below250Pct: round((100 * lo) / tot, 2),
    dcRel: Math.abs(sum / N) / peak,
    firstSample: Math.abs(mono[0]),
    lastSample: Math.abs(mono[N - 1]),
    startJumpRel: round(startJump / peak, 3),
  }
}
