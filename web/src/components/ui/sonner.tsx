import type { CSSProperties } from "react"
import { AlertTriangle, CircleCheck, Info } from "lucide-react"
import { Toaster as Sonner, type ToasterProps } from "sonner"

import { Spinner } from "@/components/ui/spinner"

/**
 * The app's one toaster (VybookujTo's): the popover surface with the floating shadow and no border, 360px, Geist,
 * the words in the foreground with a muted description, and colour only in the small glyph before them. Sonner's
 * `richColors` is always off. It follows the system theme, as the page does. Sonner styles with attribute
 * selectors, so the classes here carry `!`.
 */
const Toaster = ({ toastOptions, ...props }: ToasterProps) => (
  <Sonner
    theme="system"
    className="toaster group font-sans!"
    position="bottom-right"
    icons={{
      success: <CircleCheck className="size-4 text-success" />,
      error: <AlertTriangle className="size-4 text-destructive" />,
      warning: <AlertTriangle className="size-4 text-warning" />,
      info: <Info className="size-4 text-info" />,
      loading: <Spinner className="size-4 text-muted-foreground" />,
    }}
    style={
      {
        "--normal-bg": "var(--popover)",
        "--normal-text": "var(--popover-foreground)",
        "--normal-border": "transparent",
        "--border-radius": "var(--radius-xl)",
        "--width": "min(360px, calc(100vw - 2rem))",
      } as CSSProperties
    }
    {...props}
    toastOptions={{
      ...toastOptions,
      classNames: {
        toast: "gap-2.5! border-0! py-3! ps-3.5! pe-3! text-body! shadow-floating-md!",
        title: "font-normal! leading-snug!",
        description: "text-ui! text-muted-foreground!",
        icon: "self-start! mt-0.5!",
        actionButton:
          "h-7! rounded-md! border! border-border! bg-transparent! px-2.5! text-ui! font-medium! text-foreground! hover:bg-muted! dark:bg-input/30!",
        cancelButton: "h-7! rounded-md! bg-transparent! px-2.5! text-ui! font-medium! text-muted-foreground! hover:bg-muted!",
        ...toastOptions?.classNames,
      },
    }}
    richColors={false}
  />
)

export { Toaster }
