// Ported in part from Siteplane UI (© 2026 Lukas van Uden, Siteplane UI License): see THIRD-PARTY-NOTICES.md.
import type { ComponentProps } from "react"
import { AlertDialog as AlertDialogPrimitive } from "@base-ui/react/alert-dialog"

import { cn } from "@/lib/utils"

/**
 * A question that must be answered (Base UI AlertDialog): role="alertdialog",
 * Esc dismisses it, a click outside does nothing, so a stray click can't
 * dismiss a Delete. One padded panel: header, optional content, footer.
 *
 *   <AlertDialog open={open} onOpenChange={setOpen}>
 *     <AlertDialogPopup>
 *       <AlertDialogHeader>
 *         <AlertDialogMedia><Trash2 className="text-destructive" /></AlertDialogMedia>
 *         <AlertDialogTitle>Zmazať firmu „Tatra“?</AlertDialogTitle>
 *         <AlertDialogDescription>…</AlertDialogDescription>
 *       </AlertDialogHeader>
 *       …optional content…
 *       <AlertDialogFooter><Button variant="ghost">Späť</Button><Button variant="danger">Zmazať</Button></AlertDialogFooter>
 *     </AlertDialogPopup>
 *   </AlertDialog>
 *
 * AlertDialogPopup brings its portal and backdrop (bg-overlay); it is 400px
 * wide from sm, padded 24px, its parts 16px apart. AlertDialogMedia is the
 * optional neutral 32px tile above the title; the caller tints the glyph
 * (the state mark). The footer keeps the dismiss on the left (DialogShell's
 * rule). Phones: ConfirmDialog renders a BottomSheet instead; use this
 * directly only where that is handled.
 */
function AlertDialog(props: AlertDialogPrimitive.Root.Props) {
  return <AlertDialogPrimitive.Root {...props} />
}

function AlertDialogPopup({ className, ...props }: AlertDialogPrimitive.Popup.Props & { className?: string }) {
  return (
    <AlertDialogPrimitive.Portal>
      <AlertDialogPrimitive.Backdrop
        data-slot="alert-dialog-overlay"
        className="fixed inset-0 isolate z-50 bg-overlay duration-150 data-open:animate-in data-open:fade-in-0 data-closed:animate-out data-closed:fade-out-0"
      />
      <AlertDialogPrimitive.Popup
        data-slot="alert-dialog-content"
        className={cn(
          "fixed top-1/2 left-1/2 z-50 grid max-h-[calc(100dvh-2rem)] w-full max-w-[calc(100%-2rem)] -translate-x-1/2 -translate-y-1/2 gap-4 overflow-y-auto rounded-2xl bg-popover p-6 text-body text-popover-foreground shadow-floating-lg duration-200 outline-none sm:max-w-[400px]",
          "data-open:animate-in data-open:fade-in-0 data-open:zoom-in-95 data-closed:animate-out data-closed:fade-out-0 data-closed:zoom-out-95",
          className,
        )}
        {...props}
      />
    </AlertDialogPrimitive.Portal>
  )
}

function AlertDialogHeader({ className, ...props }: ComponentProps<"div">) {
  return <div data-slot="alert-dialog-header" className={cn("grid gap-1", className)} {...props} />
}

function AlertDialogMedia({ className, ...props }: ComponentProps<"div">) {
  return (
    <div
      data-slot="alert-dialog-media"
      aria-hidden
      className={cn("mb-2 flex size-8 items-center justify-center rounded-md bg-muted [&_svg]:size-4", className)}
      {...props}
    />
  )
}

function AlertDialogTitle({ className, ...props }: AlertDialogPrimitive.Title.Props & { className?: string }) {
  return <AlertDialogPrimitive.Title data-slot="alert-dialog-title" className={cn("text-title wrap-anywhere", className)} {...props} />
}

function AlertDialogDescription({ className, ...props }: AlertDialogPrimitive.Description.Props & { className?: string }) {
  return (
    <AlertDialogPrimitive.Description
      data-slot="alert-dialog-description"
      className={cn("text-body text-muted-foreground", className)}
      {...props}
    />
  )
}

function AlertDialogFooter({ className, ...props }: ComponentProps<"div">) {
  // A ghost dismiss bleeds by its padding: its word on the title's left edge.
  return (
    <div
      data-slot="alert-dialog-footer"
      className={cn("flex items-center justify-between gap-3 [&>[data-slot=button][data-variant=ghost]:first-child]:-ms-2.5", className)}
      {...props}
    />
  )
}

export {
  AlertDialog,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogMedia,
  AlertDialogPopup,
  AlertDialogTitle,
}
