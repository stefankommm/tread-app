import { cn } from "@/lib/utils"

/**
 * A treadmill as a quiet line drawing, for a device with no photo: a deck seen from the side and a little above,
 * its console at the far end. Generic on purpose (no maker's shape), in the current colour, 5:2.
 */
export function TreadmillDrawing({ className }: { className?: string }) {
  return (
    <svg viewBox="0 0 200 80" fill="none" aria-hidden className={cn("pointer-events-none", className)}>
      <g stroke="currentColor" strokeWidth={1.4} strokeLinejoin="round" strokeLinecap="round">
        {/* The belt and the deck's near side. */}
        <path d="M18 50 L150 56 L176 34 L48 29 Z" />
        <path d="M18 50 V56 L150 62 V56" />
        {/* The console, a low box at the far end. */}
        <path d="M150 56 L170 57 L190 36 L176 34" />
        <path d="M170 57 V64 L150 62" />
        <path d="M170 64 L190 42 V36" />
        {/* The rear roller. */}
        <path d="M18 50 C10 48 10 38 22 34 L48 29" />
        {/* Feet. */}
        <path d="M30 57.5 V61 M138 61.5 V65" />
      </g>
      {/* A few lines across the belt. */}
      <g stroke="currentColor" strokeWidth={0.8} strokeLinecap="round" opacity={0.45}>
        <path d="M54 52 L80 30.5 M86 53.5 L110 31.5 M118 55 L140 33" />
      </g>
    </svg>
  )
}
