/**
 * When the page's AudioContext is made and woken. Pure: the engine, the level and the clock are passed in, so the
 * tests drive it with fakes.
 *
 * - In Tread's own shell (the main window, the menu bar view) audio may start without a click (the host allows it,
 *   native-build.md 3), so the context is made at load: the walk's start, the goal and the walk saved are heard
 *   after a launch where nobody clicked (the app often starts in the menu bar). The popover's page is woken again
 *   each time it is shown, since WebKit keeps a hidden web view's context suspended.
 * - In a plain browser the first key or click makes it (WebKit starts one only after a gesture).
 * - Sounds Off means no context at all, made at load or later; turning them on again in the shell makes it again.
 * - Nothing sounds at load: until the page has settled (LOAD_SETTLE_MS) or the user pressed something, a sound asked
 *   for is dropped, so nothing owed from before the page was ready (an error toast of the first request, a state
 *   the page saw at once) plays as it opens. The state cues keep their own baseline as well (state-machine.ts).
 */
import type { SoundLevel } from "./settings"

/** As the state machine's PAGE_SETTLE_MS: the first moments of a page are its baseline, not news. */
export const LOAD_SETTLE_MS = 1500

export interface WakeEngine {
  readonly context: unknown
  create(): unknown
  resume(): void
  close(): void
}

export interface WakeOptions {
  /** Inside Tread's own window or menu bar view, where audio may start without a gesture. */
  shell: boolean
  level: () => SoundLevel
  now: () => number
  report?: (error: unknown) => void
}

/** What a key or pointer press carries that matters here. */
export interface Press {
  key?: string
  metaKey?: boolean
  ctrlKey?: boolean
}

export interface Waker {
  /** The page has loaded its scripts: in the shell, make and start the context now. */
  load(): void
  /** A key or pointer press. Escape and shortcuts are not a user activation in WebKit, so they make nothing. */
  press(press: Press | null): void
  /** The page (or the popover) is shown again. */
  shown(): void
  /** The sound settings changed: Off closes the context; on again in the shell makes it again. */
  settings(): void
  /** Whether a sound asked for now may play (origin "preview", the sound check, always may). */
  mayPlay(origin: "user" | "state" | "preview"): boolean
}

export function createWaker(engine: WakeEngine, { shell, level, now, report = () => {} }: WakeOptions): Waker {
  const loadedAt = now()
  let pressed = false

  const wake = (make: boolean) => {
    if (level() === "off") return
    try {
      if (!engine.context) {
        if (!make) return
        engine.create()
      }
      engine.resume()
    } catch (error) {
      report(error)
    }
  }

  return {
    load: () => {
      if (shell) wake(true)
    },
    press: (press) => {
      pressed = true
      if (press && (press.key === "Escape" || press.metaKey || press.ctrlKey)) return
      wake(true)
    },
    shown: () => wake(shell),
    settings: () => {
      if (level() === "off") {
        if (engine.context) engine.close()
      } else if (shell && !engine.context) wake(true)
    },
    mayPlay: (origin) => origin === "preview" || pressed || now() - loadedAt >= LOAD_SETTLE_MS,
  }
}
