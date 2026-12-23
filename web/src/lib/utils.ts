import { clsx, type ClassValue } from "clsx"
import { extendTailwindMerge } from "tailwind-merge"

// The type roles (index.css). tailwind-merge only knows the default scale, so
// it would read `text-caption` as a colour and drop it whenever a text colour
// followed: cn("text-caption", "text-destructive") lost the size.
// `rounded-chip` is the 4px step of the radius scale (index.css), registered
// so cn("rounded-md", "rounded-chip") keeps only the last one.
// focus-ring / focus-ring-inset are the two keyboard-focus utilities
// (index.css); one group, so a primitive's `focus-ring` gives way to a
// caller's `focus-ring-inset` instead of both setting outline-offset.
// The surface levels (round 14, index.css): the shadow-* steps join the
// shadow group (else `shadow-control` reads as a shadow colour and a later
// `shadow-none` keeps it), field-surface and its soft form are one choice,
// and the shimmer and the two easings join their groups.
const twMerge = extendTailwindMerge<"focus-ring" | "field-surface">({
  extend: {
    theme: {
      text: ["micro", "caption", "ui", "body", "body-lg", "title", "heading", "display", "stat", "hero"],
      radius: ["chip"],
      shadow: ["control", "floating-md", "floating-lg", "track", "selection"],
      animate: ["shimmer"],
      ease: ["panel", "collapse"],
    },
    classGroups: {
      "focus-ring": ["focus-ring", "focus-ring-inset"],
      "field-surface": ["field-surface", "field-surface-soft"],
    },
  },
})

export function cn(...inputs: ClassValue[]) {
  return twMerge(clsx(inputs))
}
