import { findFolded } from "@/lib/text-match"

/**
 * Marks where a search term occurs in a piece of text, so a search result
 * shows why it matched. Accent- and case-insensitive, like the server's
 * search: "gasparovic" marks „Gašparovič“.
 */
export function Highlight({ text, query }: { text: string; query: string | undefined }) {
  const hit = query ? findFolded(text, query) : null
  if (!hit) return <>{text}</>
  const [at, end] = hit
  return (
    <>
      {text.slice(0, at)}
      <mark className="rounded-sm bg-amber-200/70 text-inherit dark:bg-amber-400/30">{text.slice(at, end)}</mark>
      {text.slice(end)}
    </>
  )
}
