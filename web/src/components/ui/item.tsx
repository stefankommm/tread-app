import { mergeProps } from "@base-ui/react/merge-props"
import { useRender } from "@base-ui/react/use-render"
import { cva, type VariantProps } from "class-variance-authority"

import { Separator } from "@/components/ui/separator"
import { cn } from "@/lib/utils"

/**
 * The shared row: something to look at or open, never a form field (Field is
 * for inputs). Media, then the title and one muted line, then whatever trails
 * (a status, a time, a call button, a chevron when the row navigates).
 *
 *   <ItemGroup>
 *     <Item render={<Link to="/venue/$venueId/clients/$clientId" params={…} />}>
 *       <ItemMedia variant="icon"><Building2 /></ItemMedia>
 *       <ItemContent>
 *         <ItemTitle>Tatra banka, a. s.</ItemTitle>
 *         <ItemDescription>Next 21. 11.</ItemDescription>
 *       </ItemContent>
 *       <ItemActions><ChevronRight /></ItemActions>
 *     </Item>
 *     <ItemSeparator />
 *     …
 *   </ItemGroup>
 *
 * `render` makes the whole row the link or button (it then gets the hover
 * fill and an inset focus ring); an ordinary Item is a plain div. A row
 * that opens a record and holds its own button (a call button) can't be
 * one link: its title is an ItemOpen instead, whose hit area covers the
 * row, with ItemActions above it. Variants:
 * default (no border), outline (a bordered box), muted (a soft fill). Sizes:
 * default (about 60px with two lines: phone lists), sm (about 48px:
 * dense lists, a record's aside) and xs (32px with one line: a list inside
 * a dialog or popover, such as the removed days; media 24px). shadcn's
 * Base UI Item on this app's type roles: the title in body, the
 * description in secondary.
 */
const itemVariants = cva(
  [
    "group/item flex w-full flex-wrap items-center rounded-md border text-left text-body transition-colors outline-none focus-ring-inset [a]:hover:bg-muted/50 [button]:hover:bg-muted/50",
    // With an ItemOpen: the row's hover fill, square as a list row's, the
    // actions above its hit area.
    "has-data-[slot=item-open]:relative has-data-[slot=item-open]:rounded-none has-data-[slot=item-open]:hover:bg-muted/50 has-[[data-slot=item-open]:active]:bg-muted/50 has-data-[slot=item-open]:*:data-[slot=item-actions]:relative",
  ],
  {
    variants: {
      variant: {
        default: "border-transparent",
        outline: "border-border",
        muted: "border-transparent bg-muted/50",
      },
      size: {
        default: "gap-3 px-3.5 py-3",
        sm: "gap-2.5 px-2.5 py-2",
        xs: "gap-2 px-2 py-1.5",
      },
    },
    defaultVariants: { variant: "default", size: "default" },
  },
)

function Item({
  className,
  variant = "default",
  size = "default",
  render,
  ...props
}: useRender.ComponentProps<"div"> & VariantProps<typeof itemVariants>) {
  return useRender({
    defaultTagName: "div",
    props: mergeProps<"div">({ className: cn(itemVariants({ variant, size }), className) }, props),
    render,
    state: { slot: "item", variant, size },
  })
}

const itemMediaVariants = cva(
  "flex shrink-0 items-center justify-center gap-2 group-has-data-[slot=item-description]/item:self-start [&_svg]:pointer-events-none",
  {
    variants: {
      variant: {
        default: "bg-transparent",
        // An icon in a muted rounded square, as the empty states draw it.
        icon: "size-9 rounded-md bg-muted text-muted-foreground group-data-[size=sm]/item:size-8 group-data-[size=xs]/item:size-6 [&_svg:not([class*='size-'])]:size-4 group-data-[size=xs]/item:[&_svg:not([class*='size-'])]:size-3.5",
        image: "size-10 overflow-hidden rounded-md group-data-[size=sm]/item:size-8 group-data-[size=xs]/item:size-6 [&_img]:size-full [&_img]:object-cover",
      },
    },
    defaultVariants: { variant: "default" },
  },
)

function ItemMedia({ className, variant = "default", ...props }: React.ComponentProps<"div"> & VariantProps<typeof itemMediaVariants>) {
  return <div data-slot="item-media" data-variant={variant} className={cn(itemMediaVariants({ variant }), className)} {...props} />
}

function ItemContent({ className, ...props }: React.ComponentProps<"div">) {
  return <div data-slot="item-content" className={cn("flex min-w-0 flex-1 flex-col gap-0.5 [&+[data-slot=item-content]]:flex-none", className)} {...props} />
}

function ItemTitle({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="item-title"
      className={cn("flex min-w-0 items-center gap-2 text-body font-medium", className)}
      {...props}
    />
  )
}

function ItemDescription({ className, ...props }: React.ComponentProps<"p">) {
  return <p data-slot="item-description" className={cn("line-clamp-2 text-ui text-muted-foreground", className)} {...props} />
}

/**
 * The title of a row that opens something but also holds a button of its own
 * (Clients' call button): a button whose hit area stretches over the whole
 * Item, so a tap anywhere opens it, while ItemActions stay clickable above.
 * A link inside ItemContent needs `relative z-10` to sit above it too.
 *
 *   <Item><ItemContent><ItemTitle><ItemOpen onClick={open}>{name}</ItemOpen></ItemTitle></ItemContent>
 *     <ItemActions><PhoneLink phone={phone} variant="call" /></ItemActions></Item>
 */
function ItemOpen({ className, ...props }: React.ComponentProps<"button">) {
  return (
    <button
      type="button"
      data-slot="item-open"
      className={cn(
        "min-w-0 text-left break-words outline-none after:absolute after:inset-0 focus-visible:after:ring-2 focus-visible:after:ring-ring focus-visible:after:ring-inset",
        className,
      )}
      {...props}
    />
  )
}

/** The trailing part: a status, a time, a button, a chevron. */
function ItemActions({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="item-actions"
      className={cn("flex shrink-0 items-center gap-2 text-body text-muted-foreground [&_svg:not([class*='size-'])]:size-4", className)}
      {...props}
    />
  )
}

function ItemGroup({ className, ...props }: React.ComponentProps<"div">) {
  return <div data-slot="item-group" className={cn("group/item-group flex w-full flex-col", className)} {...props} />
}

/** A hairline between rows. */
function ItemSeparator({ className, ...props }: React.ComponentProps<typeof Separator>) {
  return <Separator data-slot="item-separator" orientation="horizontal" className={cn("my-0", className)} {...props} />
}

export { Item, ItemMedia, ItemContent, ItemTitle, ItemDescription, ItemOpen, ItemActions, ItemGroup, ItemSeparator }
