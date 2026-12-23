/**
 * The colour theme, chosen per Mac and kept in this browser's storage (it is not an app setting: each window
 * follows it at once, before the API answers). index.html reads the same key before the first paint, and follows
 * a change made in another window through the storage event.
 */
export type Theme = "system" | "light" | "dark"

const KEY = "tread-theme"

export function storedTheme(): Theme {
  try {
    const value = localStorage.getItem(KEY)
    return value === "light" || value === "dark" ? value : "system"
  } catch {
    return "system"
  }
}

/** Remembers the theme and applies it to this page. */
export function setTheme(theme: Theme) {
  try {
    if (theme === "system") localStorage.removeItem(KEY)
    else localStorage.setItem(KEY, theme)
  } catch {
    // No storage (a private window): the choice holds until the page is reloaded.
  }
  const dark = theme === "dark" || (theme === "system" && matchMedia("(prefers-color-scheme: dark)").matches)
  document.documentElement.classList.toggle("dark", dark)
}
