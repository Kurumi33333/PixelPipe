// Tiny synthesized UI sounds (Web Audio, no assets): a tick per notch, a rising/falling pair for lock/unlock, a rattle for the dice.
// The off-switch is remembered per viewer; everything is wrapped because storage and audio may both be unavailable.
const KEY = 'pixelpipe.sound'
let ctx: AudioContext | null = null

export const soundOn = () => { try { return localStorage.getItem(KEY) !== 'off' } catch { return true } }
export const setSound = (on: boolean) => { try { localStorage.setItem(KEY, on ? 'on' : 'off') } catch { /* not remembered */ } }

function tone(freq: number, ms: number, type: OscillatorType = 'square', gain = 0.04, delay = 0) {
  if (!soundOn()) return
  try {
    ctx ??= new AudioContext()
    if (ctx.state === 'suspended') void ctx.resume()
    const t0 = ctx.currentTime + delay
    const osc = ctx.createOscillator()
    const g = ctx.createGain()
    osc.type = type
    osc.frequency.setValueAtTime(freq, t0)
    g.gain.setValueAtTime(gain, t0)
    g.gain.exponentialRampToValueAtTime(0.0001, t0 + ms / 1000)
    osc.connect(g).connect(ctx.destination)
    osc.start(t0)
    osc.stop(t0 + ms / 1000 + 0.02)
  } catch { /* no audio */ }
}

/** A notch: the pitch climbs with the position, so dragging up and down is audible. */
export const tick = (i = 0, n = 1) => tone(330 + (n > 1 ? (i / (n - 1)) * 330 : 0), 45, 'triangle', 0.06)
export const lock = () => { tone(520, 60, 'square', 0.035); tone(780, 90, 'square', 0.035, 0.06) }
export const unlock = () => { tone(520, 60, 'square', 0.03); tone(360, 100, 'square', 0.03, 0.06) }
export const rattle = () => { for (let k = 0; k < 7; k++) tone(260 + Math.random() * 520, 35, 'square', 0.03, k * 0.055) }
