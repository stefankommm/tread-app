/**
 * Device profiles, photos and the manual incline for the mock (GET/PUT /api/devices/{id}/profile, GET/PUT/DELETE
 * …/photo, PUT …/incline), resolved the way the backend resolves them (Tread.Activity/DeviceProfiles.cs): what the
 * user saved, over what the driver knows about the model, over what the device reported, over Tread's defaults.
 *
 * Which treadmill the mock has comes from ?profile=<name> (README.md lists them). The sample photo is a drawing made
 * on a canvas here, never a product photo.
 */
import type {
  Connection,
  DevicePhoto,
  DeviceProfile,
  DeviceProfileSummary,
  DeviceSpec,
  DriverModelProfile,
  InclineAdjustment,
  InclineInfo,
  MinutePoint,
  ProfileSource,
  SavedDevice,
  SessionSummary,
} from "@/lib/api-types"

import { type MockDay, toIso } from "./history"
import { MockProblem } from "./world"

/** The mock's treadmill, as ?profile=<name> picks it. */
export type ProfileOption =
  /** A URTM028 the Urevo driver knows (the E3S's facts), with a photo and a product link. The default. */
  | "e3s"
  /** The same pad with no photo. */
  | "no-photo"
  /** The same pad with its manual incline switched on (a walk under way is recorded at 3 %). */
  | "incline-on"
  /** A generic FTMS treadmill no driver knows: no maker, no model, no specifications, no photo, no incline. */
  | "generic"
  /** A treadmill with a motorised incline: the user cannot switch it, the treadmill sets it. */
  | "motorised"
  /** The pad, plus a second saved treadmill (a generic one) that is not connected. */
  | "two"
  /** The pad with a photo the engine cannot draw (a HEIC on a WebKit without it, or damaged bytes). */
  | "broken-photo"

const OPTIONS: ProfileOption[] = ["e3s", "no-photo", "incline-on", "generic", "motorised", "two", "broken-photo"]

export function profileFromAddress(): ProfileOption {
  const asked = new URLSearchParams(location.search).get("profile") as ProfileOption | null
  return asked && OPTIONS.includes(asked) ? asked : "e3s"
}

/** What a device says about itself when it connects; the connected card shows these. */
export interface DeviceFacts {
  name: string
  driverId: string
  driverName: string
  manufacturer: string | null
  model: string | null
  firmware: string | null
  details: Record<string, string>
  minSpeedKmh: number
  maxSpeedKmh: number
}

/** The URTM028 as the Urevo driver describes it (src/Tread.Drivers.Urevo/UrevoModels.cs). */
export const URTM028_PROFILE: DriverModelProfile = {
  productName: "UREVO Spacewalk E3S",
  specs: [
    { label: "Max speed", value: "6 km/h" },
    { label: "Max incline", value: "3 %" },
    { label: "Incline adjustment", value: "Manual (fold-out feet, one position)" },
    { label: "Running surface", value: "100 × 40 cm" },
    { label: "Max user weight", value: "120 kg" },
    { label: "Dimensions", value: "121 × 53 × 12.5 cm" },
    { label: "Weight", value: "18.5 kg" },
    { label: "Motor", value: "2.25 HP peak, 0.75 HP continuous" },
    { label: "Display", value: "Numeric LED" },
  ],
  maxInclinePercent: 3,
  inclineAdjustment: "manual",
  lubricationIntervalKm: 200,
  lubricationAdvice: "5-10 ml of lubricant at the centre of the deck, under the belt; too much makes the belt slip.",
  keepsPausedSessionMinutes: 10,
  source: "https://www.fitham.cz/bezecky-pas-urevo-spacewalk-e3s_z38240/ (read 2026-11-25) and the URTM028 manual",
}

/** A made-up treadmill with a motorised incline, as a driver for it would describe it. */
const MOTORISED_PROFILE: DriverModelProfile = {
  productName: "Northwind Climb 12",
  specs: [
    { label: "Max speed", value: "6 km/h" },
    { label: "Max incline", value: "12 %" },
    { label: "Incline adjustment", value: "Motorised, 0.5 % steps" },
    { label: "Running surface", value: "130 × 45 cm" },
    { label: "Max user weight", value: "136 kg" },
  ],
  maxInclinePercent: 12,
  inclineAdjustment: "motorised",
  lubricationIntervalKm: 500,
  lubricationAdvice: null,
  keepsPausedSessionMinutes: null,
  source: "The Climb 12 owner's manual",
}

export const URTM028_FACTS: Omit<DeviceFacts, "name"> = {
  driverId: "urevo",
  driverName: "Urevo walking pads",
  manufacturer: "Urevo",
  model: "URTM028",
  firmware: "1.2.0",
  details: { Protocol: "Urevo serial over BLE (FFF0)", Address: "6C:4E:21:9A:0F:33" },
  minSpeedKmh: 1,
  maxSpeedKmh: 6,
}

const GENERIC_FACTS: DeviceFacts = {
  name: "FS-3A91C2",
  driverId: "ftms",
  driverName: "FTMS treadmills",
  manufacturer: null,
  model: null,
  firmware: null,
  details: { Protocol: "Bluetooth FTMS (1826)", Address: "D2:11:7B:40:9E:05" },
  minSpeedKmh: 1,
  maxSpeedKmh: 6,
}

const MOTORISED_FACTS: DeviceFacts = {
  name: "Climb 12",
  driverId: "ftms",
  driverName: "FTMS treadmills",
  manufacturer: "Northwind",
  model: "NW-C12",
  firmware: "3.4.1",
  details: { Protocol: "Bluetooth FTMS (1826)", Address: "E8:20:5C:11:7A:42" },
  minSpeedKmh: 0.8,
  maxSpeedKmh: 6,
}

/** What the user saved; undefined is "not saved" (the driver's or the device's value applies). */
interface Saved {
  productName?: string
  productUrl?: string
  purchaseDate?: string
  warrantyMonths?: number
  specs?: DeviceSpec[]
  maxInclinePercent?: number
  inclineAdjustment?: InclineAdjustment
  lubricationIntervalKm?: number
}

interface StoredPhoto {
  blob: Promise<Blob>
  info: DevicePhoto
}

interface Rec {
  facts: DeviceFacts
  driver: DriverModelProfile | null
  saved: Saved
  inclineOn: boolean
  photo: StoredPhoto | null
}

const MAX_PHOTO_BYTES = 10 * 1024 * 1024

/**
 * The incline factor Tread applies to the pad's energy (the ACSM walking equation's ratio, api-types.ts "Energy and
 * incline"): (3.5 + 0.1 v + 1.8 v g) / (3.5 + 0.1 v), v in metres a minute, g the grade.
 */
export function inclineFactor(kmh: number, percent: number): number {
  if (percent <= 0 || kmh <= 0) return 1
  const v = (kmh * 1000) / 60
  return (3.5 + 0.1 * v + 1.8 * v * (percent / 100)) / (3.5 + 0.1 * v)
}

export class MockProfiles {
  readonly option: ProfileOption
  private recs = new Map<number, Rec>()
  /** What the live walk was recorded at so far, per session id: the pad's own energy and the incline over time. */
  private walks = new Map<number, { deviceKcal: number; seconds: number; inclineSeconds: number; percentSeconds: number }>()

  constructor(option: ProfileOption) {
    this.option = option
  }

  /** The first saved device's facts and profile, by the option. */
  primary(id: number, name: string): DeviceFacts {
    const o = this.option
    if (o === "generic") return this.add(id, GENERIC_FACTS, null, {}, false, false)
    if (o === "motorised") return this.add(id, MOTORISED_FACTS, MOTORISED_PROFILE, {}, false, false)
    const facts = { ...URTM028_FACTS, name }
    // The product link came from the imports folder: a value the user's files gave, so it reads as theirs.
    return this.add(id, facts, URTM028_PROFILE, { productUrl: "https://www.fitham.cz/bezecky-pas-urevo-spacewalk-e3s_z38240/" }, o !== "no-photo", o === "incline-on")
  }

  /** The second saved device of ?profile=two: a generic treadmill, not connected. */
  secondary(id: number): DeviceFacts | null {
    if (this.option !== "two") return null
    return this.add(id, { ...GENERIC_FACTS, name: "Office treadmill" }, null, {}, false, false)
  }

  private add(id: number, facts: DeviceFacts, driver: DriverModelProfile | null, saved: Saved, photo: boolean, inclineOn: boolean): DeviceFacts {
    this.recs.set(id, {
      facts,
      driver,
      saved,
      inclineOn,
      photo: !photo
        ? null
        : this.option === "broken-photo"
          ? // A JPEG's first bytes and then nothing a decoder can use: the backend keeps it, WebKit cannot draw it.
            { blob: Promise.resolve(new Blob([new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 0, 16, 0x4a, 0x46, 0x49, 0x46, 0, 1, 2, 3, 4, 5])], { type: "image/jpeg" })), info: { contentType: "image/jpeg", bytes: 16, updatedAt: toIso(new Date(Date.now() - 86_400_000)), version: "broken-1" } }
          : { blob: drawSamplePhoto(), info: { contentType: "image/png", bytes: 61_440, updatedAt: toIso(new Date(Date.now() - 86_400_000)), version: "sample-1" } },
    })
    return facts
  }

  /** The saved devices with their facts and profiles: the first by the option, a second one for ?profile=two. Also
   * gives the pad's past walks its incline when its incline can be switched. */
  apply(saved: SavedDevice[], days: Map<string, MockDay>): SavedDevice[] {
    const first = saved[0]
    if (!first) return saved
    const facts = this.primary(first.id, first.name)
    const out: SavedDevice[] = [{ ...first, name: facts.name, driverId: facts.driverId, driverName: facts.driverName, model: facts.model, firmware: facts.firmware }]
    const incline = this.incline(first.id)
    if (incline.switchable && incline.maxPercent) addInclineHistory(days, first.id, incline.maxPercent)
    const second = this.secondary(first.id + 1)
    if (second) {
      out.push({
        ...first,
        id: first.id + 1,
        name: second.name,
        driverId: second.driverId,
        driverName: second.driverName,
        model: second.model,
        firmware: second.firmware,
        autoConnect: false,
        lastConnectedAt: toIso(new Date(Date.now() - 9 * 86_400_000)),
      })
    }
    return out.map((s) => ({ ...s, profile: this.summary(s.id) }))
  }

  /** A saved device with its profile as it is now. */
  freshSaved(device: SavedDevice): SavedDevice {
    return this.recs.has(device.id) ? { ...device, profile: this.summary(device.id) } : device
  }

  /** The connection with the connected device's profile as it is now (the incline changes it). */
  freshConnection(connection: Connection): Connection {
    const d = connection.device
    return d && this.recs.has(d.id) ? { ...connection, device: { ...d, profile: this.summary(d.id) } } : connection
  }

  facts(id: number): DeviceFacts | null {
    return this.recs.get(id)?.facts ?? null
  }

  rename(id: number, name: string) {
    const rec = this.recs.get(id)
    if (rec) rec.facts = { ...rec.facts, name }
  }

  forget(id: number) {
    this.recs.delete(id)
  }

  private rec(id: number): Rec {
    const rec = this.recs.get(id)
    if (!rec) throw new MockProblem(404, "There is no such treadmill.")
    return rec
  }

  // ---- the profile ----------------------------------------------------------------------------------------

  profile(id: number): DeviceProfile {
    const rec = this.rec(id)
    const { saved, driver, facts } = rec
    const reportedName = [facts.manufacturer, facts.model].filter(Boolean).join(" ") || facts.name
    const text = (user?: string, fromDriver?: string | null, device?: string | null): [string | null, ProfileSource] =>
      user?.trim() ? [user, "user"] : fromDriver?.trim() ? [fromDriver, "driver"] : device?.trim() ? [device, "device"] : [null, "none"]
    const pick = <T,>(user: T | undefined, fromDriver: T | null | undefined, device: T | null, fallback: T | null): [T | null, ProfileSource] =>
      user !== undefined ? [user, "user"] : fromDriver != null ? [fromDriver, "driver"] : device != null ? [device, "device"] : fallback != null ? [fallback, "default"] : [null, "none"]

    const [productName, productNameFrom] = text(saved.productName, driver?.productName, reportedName)
    const [productUrl, productUrlFrom] = text(saved.productUrl)
    const [warranty, warrantyFrom] = pick(saved.warrantyMonths, null, null, 24)
    // The mock's FTMS treadmills report no speed range, so a generic one has no specifications at all.
    const reportedSpecs: DeviceSpec[] | null = null
    const [specs, specsFrom]: [DeviceSpec[], ProfileSource] = saved.specs
      ? [saved.specs, "user"]
      : driver
        ? [driver.specs, "driver"]
        : reportedSpecs
          ? [reportedSpecs, "device"]
          : [[], "none"]
    const [maxIncline, maxInclineFrom] = pick(saved.maxInclinePercent, driver?.maxInclinePercent, null, null)
    const [adjustment, adjustmentFrom] = pick<InclineAdjustment>(saved.inclineAdjustment, driver?.inclineAdjustment, "none", null)
    const [interval, intervalFrom] = pick(saved.lubricationIntervalKm, driver?.lubricationIntervalKm, null, 200)

    return {
      deviceId: id,
      productName: productName ?? facts.name,
      productUrl,
      purchaseDate: saved.purchaseDate ?? null,
      warrantyMonths: warranty ?? 24,
      specs,
      maxInclinePercent: maxIncline,
      inclineAdjustment: adjustment ?? "none",
      lubricationIntervalKm: interval ?? 200,
      lubricationAdvice: driver?.lubricationAdvice ?? null,
      keepsPausedSessionMinutes: driver?.keepsPausedSessionMinutes ?? null,
      factsSource: driver?.source ?? null,
      sources: {
        productName: productNameFrom,
        productUrl: productUrlFrom,
        purchaseDate: saved.purchaseDate ? "user" : "none",
        warrantyMonths: warrantyFrom,
        specs: specsFrom,
        maxInclinePercent: maxInclineFrom,
        inclineAdjustment: adjustmentFrom,
        lubricationIntervalKm: intervalFrom,
      },
      driverProfile: driver,
      photo: rec.photo?.info ?? null,
      incline: this.incline(id),
    }
  }

  incline(id: number): InclineInfo {
    const rec = this.rec(id)
    const adjustment = rec.saved.inclineAdjustment ?? rec.driver?.inclineAdjustment ?? "none"
    const maxPercent = rec.saved.maxInclinePercent ?? rec.driver?.maxInclinePercent ?? null
    const switchable = adjustment === "manual" && (maxPercent ?? 0) > 0
    const on = rec.inclineOn
    return { adjustment, maxPercent, switchable, on, appliedPercent: on && switchable ? maxPercent! : 0 }
  }

  summary(id: number): DeviceProfileSummary {
    const p = this.profile(id)
    return { productName: p.productName, hasPhoto: !!p.photo, photoVersion: p.photo?.version ?? null, incline: p.incline }
  }

  /** The incline the readings are recorded at now (0 for an unknown device). */
  appliedPercent(id: number): number {
    return this.recs.has(id) ? this.incline(id).appliedPercent : 0
  }

  /** PUT …/profile: only the fields sent change; null goes back to the driver's or the device's value. */
  update(id: number, body: unknown): DeviceProfile {
    const rec = this.rec(id)
    if (!body || typeof body !== "object" || Array.isArray(body)) throw new MockProblem(400, "Send the profile's fields as a JSON object.")
    const next: Saved = { ...rec.saved }
    for (const [field, value] of Object.entries(body as Record<string, unknown>)) {
      const clear = value === null
      switch (field) {
        case "productName":
          if (!clear && (typeof value !== "string" || value.length > 100)) throw new MockProblem(400, "The product name can be at most 100 characters.")
          next.productName = clear || !(value as string).trim() ? undefined : (value as string).trim()
          break
        case "productUrl":
          if (!clear && (typeof value !== "string" || value.length > 500 || !/^https?:\/\/[^\s]+$/i.test(value.trim())))
            throw new MockProblem(400, "The product link must be an http or https address of at most 500 characters.")
          next.productUrl = clear ? undefined : (value as string).trim()
          break
        case "purchaseDate":
          if (!clear && (typeof value !== "string" || !/^\d{4}-\d{2}-\d{2}$/.test(value))) throw new MockProblem(400, "Give the purchase date as YYYY-MM-DD.")
          next.purchaseDate = clear ? undefined : (value as string)
          break
        case "warrantyMonths":
          if (!clear && !(Number.isInteger(value) && (value as number) >= 0 && (value as number) <= 240))
            throw new MockProblem(400, "The warranty must be a whole number of months between 0 and 240.")
          next.warrantyMonths = clear ? undefined : (value as number)
          break
        case "specs":
          next.specs = clear ? undefined : readSpecs(value)
          break
        case "maxInclinePercent":
          if (!clear && !(typeof value === "number" && value >= 0 && value <= 40)) throw new MockProblem(400, "The max incline must be between 0 and 40 %.")
          next.maxInclinePercent = clear ? undefined : (value as number)
          break
        case "inclineAdjustment":
          if (!clear && value !== "none" && value !== "manual" && value !== "motorised")
            throw new MockProblem(400, 'The incline adjustment must be "none", "manual" or "motorised".')
          next.inclineAdjustment = clear ? undefined : (value as InclineAdjustment)
          break
        case "lubricationIntervalKm":
          if (!clear && !(typeof value === "number" && value >= 10 && value <= 10_000)) throw new MockProblem(400, "The lubrication interval must be between 10 and 10000 km.")
          next.lubricationIntervalKm = clear ? undefined : (value as number)
          break
        default:
          throw new MockProblem(400, `The profile has no field "${field}".`)
      }
    }
    rec.saved = next
    // An incline that can no longer be switched is no longer on.
    if (!this.incline(id).switchable) rec.inclineOn = false
    return this.profile(id)
  }

  /** PUT …/incline. */
  setIncline(id: number, on: unknown): InclineInfo {
    const rec = this.rec(id)
    if (typeof on !== "boolean") throw new MockProblem(400, "Send { on: true } or { on: false }.")
    if (on && !this.incline(id).switchable)
      throw new MockProblem(409, "This treadmill has no manual incline of a known height: set its incline adjustment to manual and its max incline in its profile.")
    rec.inclineOn = on
    return this.incline(id)
  }

  // ---- the photo ------------------------------------------------------------------------------------------

  async photo(id: number): Promise<{ blob: Blob; info: DevicePhoto }> {
    const rec = this.rec(id)
    if (!rec.photo) throw new MockProblem(404, "This treadmill has no photo.")
    return { blob: await rec.photo.blob, info: rec.photo.info }
  }

  /** PUT …/photo: JPEG, PNG, WebP or HEIC, told by its first bytes; at most 10 MB. Kept as sent. */
  async putPhoto(id: number, file: Blob | null): Promise<DevicePhoto> {
    const rec = this.rec(id)
    if (!file) throw new MockProblem(400, "The request has no file in a field named file.")
    if (file.size > MAX_PHOTO_BYTES) throw new MockProblem(413, "The photo is too big: at most 10 MB.")
    if (file.size === 0) throw new MockProblem(400, "The photo is empty.")
    const type = sniff(new Uint8Array(await file.slice(0, 16).arrayBuffer()))
    if (!type) throw new MockProblem(400, "That is not a photo Tread keeps: send a JPEG, PNG, WebP or HEIC image.")
    const info: DevicePhoto = { contentType: type, bytes: file.size, updatedAt: toIso(new Date()), version: Math.random().toString(36).slice(2, 10) }
    rec.photo = { blob: Promise.resolve(file.slice(0, file.size, type)), info }
    return info
  }

  deletePhoto(id: number) {
    this.rec(id).photo = null
  }

  // ---- the live walk's incline ----------------------------------------------------------------------------

  /** Adds `seconds` of the live walk: the pad's own energy in them and the incline they were recorded at. */
  record(sessionId: number, seconds: number, deviceKcal: number, percent: number) {
    const w = this.walks.get(sessionId) ?? { deviceKcal: 0, seconds: 0, inclineSeconds: 0, percentSeconds: 0 }
    w.deviceKcal += deviceKcal
    w.seconds += seconds
    if (percent > 0) w.inclineSeconds += seconds
    w.percentSeconds += percent * seconds
    this.walks.set(sessionId, w)
  }

  /** The live walk's pad energy, average incline and whether it changed; null for a walk with nothing recorded. */
  walk(sessionId: number): { deviceKcal: number; inclinePercent: number; inclineMixed: boolean } | null {
    const w = this.walks.get(sessionId)
    if (!w || w.seconds === 0) return null
    return {
      deviceKcal: w.deviceKcal,
      inclinePercent: Math.round((w.percentSeconds / w.seconds) * 10) / 10,
      inclineMixed: w.inclineSeconds > 0 && w.inclineSeconds < w.seconds,
    }
  }
}

function readSpecs(value: unknown): DeviceSpec[] {
  if (!Array.isArray(value)) throw new MockProblem(400, "Each specification is { label, value }, both text.")
  if (value.length > 50) throw new MockProblem(400, "At most 50 specifications.")
  return value.map((s) => {
    if (!s || typeof s.label !== "string" || typeof s.value !== "string") throw new MockProblem(400, "Each specification is { label, value }, both text.")
    const label = s.label.trim()
    const v = s.value.trim()
    if (label.length === 0 || label.length > 60) throw new MockProblem(400, "A specification's label must be 1 to 60 characters.")
    if (v.length > 200) throw new MockProblem(400, "A specification's value can be at most 200 characters.")
    return { label, value: v }
  })
}

function sniff(b: Uint8Array): DevicePhoto["contentType"] | null {
  const ascii = (from: number, to: number) => String.fromCharCode(...b.slice(from, to))
  if (b[0] === 0xff && b[1] === 0xd8 && b[2] === 0xff) return "image/jpeg"
  if (b[0] === 0x89 && ascii(1, 4) === "PNG") return "image/png"
  if (ascii(0, 4) === "RIFF" && ascii(8, 12) === "WEBP") return "image/webp"
  if (ascii(4, 8) === "ftyp" && /^(heic|heix|mif1|msf1)$/.test(ascii(8, 12))) return "image/heic"
  return null
}

// ---- history ------------------------------------------------------------------------------------------------

/**
 * Gives some of the pad's past walks its manual incline, as if the user had raised it: about one walk in three of the
 * last 60 days at 3 % for the whole walk, and about one in seven for part of it. Tread's energy is then the pad's
 * own times the incline factor; the pad's own stays as it counted. Deterministic by the walk's start.
 */
export function addInclineHistory(days: Map<string, MockDay>, deviceId: number, percent: number) {
  const recent = [...days.keys()].sort().slice(-60)
  for (const date of recent) {
    for (const s of days.get(date)!.sessions) {
      if (s.deviceId !== deviceId) continue
      const key = Number(s.startedAt.slice(11, 13)) * 60 + Number(s.startedAt.slice(14, 16)) + Number(date.slice(8, 10))
      const share = key % 7 === 0 ? 0.45 : key % 3 === 0 ? 1 : 0
      if (share === 0) continue
      const factor = inclineFactor(s.avgSpeedKmh, percent)
      s.inclinePercent = Math.round(percent * share * 10) / 10
      s.inclineMixed = share < 1
      s.energyKcal = Math.round(s.deviceEnergyKcal * (1 + (factor - 1) * share))
    }
  }
}

/** A minute of a past walk at its incline: the first part of a mixed walk was on the incline. */
export function minuteIncline(session: SessionSummary, index: number, count: number, maxPercent: number): Pick<MinutePoint, "inclinePercent"> {
  if (session.inclinePercent <= 0) return { inclinePercent: 0 }
  if (!session.inclineMixed) return { inclinePercent: session.inclinePercent }
  return { inclinePercent: index < Math.round((count * session.inclinePercent) / maxPercent) ? maxPercent : 0 }
}

// ---- the sample photo ---------------------------------------------------------------------------------------

/**
 * The mock's sample photo: a walking pad drawn on a canvas (a slim deck seen from the side and a little above, its
 * console at the far end), 1200 × 400 on a transparent ground, as a PNG. Drawn here so no product photo is needed.
 */
export function drawSamplePhoto(): Promise<Blob> {
  const canvas = document.createElement("canvas")
  canvas.width = 1200
  canvas.height = 400
  const c = canvas.getContext("2d")
  if (!c) return Promise.resolve(new Blob([], { type: "image/png" }))
  const poly = (points: [number, number][]) => {
    c.beginPath()
    points.forEach(([x, y], i) => (i ? c.lineTo(x, y) : c.moveTo(x, y)))
    c.closePath()
  }

  // The shadow on the floor.
  const shadow = c.createRadialGradient(620, 318, 20, 620, 318, 540)
  shadow.addColorStop(0, "rgba(0,0,0,0.28)")
  shadow.addColorStop(1, "rgba(0,0,0,0)")
  c.save()
  c.scale(1, 0.16)
  c.fillStyle = shadow
  c.beginPath()
  c.ellipse(620, 318 / 0.16, 560, 300, 0, 0, Math.PI * 2)
  c.fill()
  c.restore()

  // Feet.
  c.fillStyle = "#15171a"
  for (const [x, y] of [[170, 300], [930, 318], [300, 262], [1010, 268]] as [number, number][]) c.fillRect(x, y, 22, 14)

  // The deck's near side, with its thin accent line.
  const side = c.createLinearGradient(0, 250, 0, 320)
  side.addColorStop(0, "#2b2e34")
  side.addColorStop(1, "#16181b")
  c.fillStyle = side
  poly([[96, 252], [960, 286], [960, 318], [96, 284]])
  c.fill()
  c.strokeStyle = "#e8a33a"
  c.lineWidth = 3
  c.beginPath()
  c.moveTo(130, 262)
  c.lineTo(900, 292)
  c.stroke()

  // The belt on top, finely ribbed.
  const top: [number, number][] = [[96, 252], [960, 286], [1040, 176], [232, 150]]
  const belt = c.createLinearGradient(0, 150, 0, 286)
  belt.addColorStop(0, "#4a4f58")
  belt.addColorStop(1, "#30343b")
  c.fillStyle = belt
  poly(top)
  c.fill()
  c.save()
  poly(top)
  c.clip()
  c.strokeStyle = "rgba(255,255,255,0.05)"
  c.lineWidth = 1
  for (let x = -200; x < 1200; x += 7) {
    c.beginPath()
    c.moveTo(x, 290)
    c.lineTo(x + 130, 140)
    c.stroke()
  }
  c.restore()
  // The side rails along the belt.
  c.strokeStyle = "#5d636e"
  c.lineWidth = 4
  c.beginPath()
  c.moveTo(96, 252)
  c.lineTo(960, 286)
  c.stroke()
  c.strokeStyle = "#3d4148"
  c.beginPath()
  c.moveTo(232, 150)
  c.lineTo(1040, 176)
  c.stroke()

  // The rounded rear roller cover.
  c.fillStyle = "#24272c"
  c.beginPath()
  c.ellipse(118, 232, 34, 54, -0.5, 0, Math.PI * 2)
  c.fill()
  c.fillStyle = "#3a3e45"
  c.beginPath()
  c.ellipse(112, 228, 18, 34, -0.5, 0, Math.PI * 2)
  c.fill()

  // The console at the far end: a low housing with a small LED display.
  const housingTop: [number, number][] = [[930, 182], [1098, 190], [1132, 128], [972, 120]]
  const housingSide: [number, number][] = [[930, 182], [1098, 190], [1098, 300], [960, 318], [960, 286]]
  c.fillStyle = "#1d1f23"
  poly(housingSide)
  c.fill()
  c.fillStyle = "#2f3238"
  poly(housingTop)
  c.fill()
  c.fillStyle = "#121315"
  poly([[1098, 190], [1132, 128], [1132, 236], [1098, 300]])
  c.fill()
  c.fillStyle = "#0b0c0d"
  c.beginPath()
  c.roundRect(1000, 200, 80, 34, 6)
  c.fill()
  c.fillStyle = "#ffb547"
  c.font = "600 24px ui-monospace, Menlo, monospace"
  c.fillText("3.2", 1016, 225)
  c.fillStyle = "#e8a33a"
  c.fillRect(948, 150, 60, 5)

  return new Promise((resolve) => canvas.toBlob((blob) => resolve(blob ?? new Blob([], { type: "image/png" })), "image/png"))
}
