/**
 * Matching a search the way the server does (accent- and case-insensitive
 * "contains"), to show why a result matched: "gasparovic" finds and marks
 * „Gašparovič“.
 */

/** Lower-case, without diacritics: „Gašparovič“ → "gasparovic". */
export function foldText(text: string): string {
  return text.normalize("NFD").replace(/\p{Diacritic}/gu, "").toLocaleLowerCase()
}

/**
 * Where `query` occurs in `text`, accent- and case-insensitively: the
 * [start, end) range in `text` itself (so it can be marked), or null.
 */
export function findFolded(text: string, query: string): [number, number] | null {
  const q = foldText(query.trim())
  if (!q) return null
  // The folded text, and for each of its characters the index in `text` it came from.
  let folded = ""
  const origin: number[] = []
  for (let i = 0; i < text.length; ) {
    const ch = String.fromCodePoint(text.codePointAt(i)!)
    const f = foldText(ch)
    for (let k = 0; k < f.length; k++) origin.push(i)
    folded += f
    i += ch.length
  }
  const at = folded.indexOf(q)
  if (at < 0) return null
  const end = at + q.length
  return [origin[at], end < origin.length ? origin[end] : text.length]
}

/**
 * Whether a search reads as a phone number that this phone holds, as the
 * events search matches it: 4+ digits, separators ignored, and the +421 /
 * 00421 / 0 prefix dropped on both sides.
 */
export function phoneMatches(phone: string | null | undefined, query: string): boolean {
  if (!phone || !/^[\d\s+()/.-]+$/.test(query.trim())) return false
  const core = (s: string) => s.replace(/\D/g, "").replace(/^(00421|421|0)/, "")
  const q = core(query)
  return q.length >= 4 && core(phone).includes(q)
}
