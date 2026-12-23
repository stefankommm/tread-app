import type { ComponentProps } from "react"

import { Separator } from "@/components/ui/separator"
import { cn } from "@/lib/utils"

/**
 * Controls joined into one (shadcn's button group): Začiatok – Koniec as two
 * time triggers with a dash between. Inner corners square off and borders
 * between children collapse; raised triggers keep their own shadow-control
 * rim, and where two rims meet they read as one join. A focused child rises
 * above its neighbours so its outline isn't cut.
 *
 *   <ButtonGroup aria-label={t`Time`}>
 *     <TimeSelect … />
 *     <ButtonGroupText>–</ButtonGroupText>
 *     <TimeSelect … />
 *   </ButtonGroup>
 *
 * `orientation="vertical"` stacks them. ButtonGroupText: a raised, muted
 * label ("€", "–"); ButtonGroupSeparator: a hairline between two children.
 */
function ButtonGroup({ className, orientation = "horizontal", ...props }: ComponentProps<"div"> & { orientation?: "horizontal" | "vertical" }) {
  return (
    <div
      role="group"
      data-slot="button-group"
      data-orientation={orientation}
      className={cn(
        "flex w-fit items-stretch [&>*]:focus-visible:z-10",
        // "Not last" skips the hidden inputs a Base UI Select or Combobox
        // root (TimeSelect) renders after its trigger, else the last
        // trigger lost its outer corners.
        orientation === "horizontal"
          ? "[&>*:not(:first-child)]:rounded-s-none [&>*:not(:first-child)]:border-s-0 [&>*:has(~:not(input[aria-hidden=true],input[type=hidden]))]:rounded-e-none"
          : "flex-col [&>*:not(:first-child)]:rounded-t-none [&>*:not(:first-child)]:border-t-0 [&>*:has(~:not(input[aria-hidden=true],input[type=hidden]))]:rounded-b-none",
        className,
      )}
      {...props}
    />
  )
}

function ButtonGroupText({ className, ...props }: ComponentProps<"div">) {
  return <div data-slot="button-group-text" className={cn("flex items-center rounded-md bg-card px-2 text-body font-normal text-muted-foreground shadow-control", className)} {...props} />
}

function ButtonGroupSeparator({ className, ...props }: ComponentProps<typeof Separator>) {
  return (
    <Separator
      data-slot="button-group-separator"
      orientation="vertical"
      className={cn("self-stretch bg-border data-vertical:w-(--hairline)", className)}
      {...props}
    />
  )
}

export { ButtonGroup, ButtonGroupText, ButtonGroupSeparator }
