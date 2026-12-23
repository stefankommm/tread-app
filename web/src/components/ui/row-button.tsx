import { mergeProps } from "@base-ui/react/merge-props"
import { useRender } from "@base-ui/react/use-render"

import { cn } from "@/lib/utils"

/**
 * A full-bleed clickable row inside a padded card or rail (an event in a
 * client's datebook, a person under "Run by", a company's people): the hover
 * fill bleeds one padding step (px-2) past the column on both sides, centred.
 *
 *   <RowButton onClick={() => navigate(…)}>
 *     <Avatar … /> <span className="min-w-0 flex-1 truncate">{name}</span>
 *   </RowButton>
 *
 * The width is written in the spacing unit (calc(100% + spacing*4)),
 * matching the -mx-2, so the fill stays centred whatever the unit. Inset focus ring: the row sits flush with
 * a scrolling column that would clip an outside one.
 *
 * Defaults: gap-2.5, py-1.5, rounded-md, hover:bg-muted/50. A taller row
 * (the datebook) passes `className="gap-3 py-2"`. Renders a <button
 * type="button">; `render={<Link … />}` for a link.
 */
export function RowButton({
  className,
  render,
  ...props
}: useRender.ComponentProps<"button">) {
  return useRender({
    defaultTagName: "button",
    props: mergeProps<"button">(
      {
        type: render ? undefined : "button",
        className: cn(
          "-mx-2 flex w-[calc(100%+(var(--spacing)*4))] items-center gap-2.5 rounded-md px-2 py-1.5 text-left transition-colors outline-none hover:bg-muted/50 focus-ring-inset",
          className,
        ),
      },
      props,
    ),
    render,
  })
}
