import type { Variants } from "motion/react"

/**
 * A list that reveals its rows one at a time on mount instead of all at
 * once — used by the Calendar/Gantt keyboard-shortcut help popovers so both
 * cascade open the same way. Apply to the list container (`initial="hidden"
 * animate="visible"`) and to each row.
 */
export const staggerListVariants: Variants = {
  hidden: {},
  visible: { transition: { staggerChildren: 0.05, delayChildren: 0.03 } },
}

export const staggerItemVariants: Variants = {
  hidden: { opacity: 0, y: -4 },
  visible: { opacity: 1, y: 0, transition: { duration: 0.15, ease: "easeOut" } },
}
