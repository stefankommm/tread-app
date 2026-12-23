import { cn } from "@/lib/utils"

/**
 * A bordered panel on the page: a stat, a "first steps" list, a section of
 * a record's main column. Use it instead of a hand-rolled `rounded-xl border
 * bg-card` box. Not for rows (Item) or for a whole page.
 *
 *   <Card>
 *     <CardHeader>
 *       <CardTitle>Upcoming</CardTitle>
 *       <CardDescription>The next 14 days</CardDescription>
 *       <CardAction><Button size="sm" variant="ghost">…</Button></CardAction>
 *     </CardHeader>
 *     <CardContent>…</CardContent>
 *     <CardFooter>…</CardFooter>
 *   </Card>
 *
 * shadcn's Base UI card: 16px padding, the title in the section-title role.
 * `size="sm"` tightens it for dense grids (stat tiles on a phone).
 */
function Card({ className, size = "default", ...props }: React.ComponentProps<"div"> & { size?: "default" | "sm" }) {
  return (
    <div
      data-slot="card"
      data-size={size}
      className={cn(
        // --table-edge: a Table inside lines its first column up with the title.
        "group/card flex flex-col gap-4 overflow-hidden rounded-xl border bg-card py-4 text-body text-card-foreground shadow-xs [--table-edge:--spacing(4)] has-data-[slot=card-footer]:pb-0 data-[size=sm]:gap-3 data-[size=sm]:py-3",
        className,
      )}
      {...props}
    />
  )
}

function CardHeader({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="card-header"
      className={cn(
        "grid auto-rows-min items-start gap-1 px-4 group-data-[size=sm]/card:px-3 has-data-[slot=card-action]:grid-cols-[1fr_auto] has-data-[slot=card-description]:grid-rows-[auto_auto] [.border-b]:pb-4",
        className,
      )}
      {...props}
    />
  )
}

/** `as="h2"` (or h3) where the card is a section of the page, so the title is in the heading outline. */
function CardTitle({ className, as: Title = "div", ...props }: Omit<React.ComponentProps<"div">, "ref"> & { as?: "div" | "h2" | "h3" }) {
  return <Title data-slot="card-title" className={cn("text-title group-data-[size=sm]/card:text-body group-data-[size=sm]/card:font-medium", className)} {...props} />
}

function CardDescription({ className, ...props }: React.ComponentProps<"div">) {
  return <div data-slot="card-description" className={cn("text-body text-muted-foreground", className)} {...props} />
}

/** Top right of the header, beside the title and description. */
function CardAction({ className, ...props }: React.ComponentProps<"div">) {
  return <div data-slot="card-action" className={cn("col-start-2 row-span-2 row-start-1 self-start justify-self-end", className)} {...props} />
}

function CardContent({ className, ...props }: React.ComponentProps<"div">) {
  return <div data-slot="card-content" className={cn("px-4 group-data-[size=sm]/card:px-3", className)} {...props} />
}

function CardFooter({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="card-footer"
      className={cn("flex items-center gap-2 border-t bg-muted/50 p-4 group-data-[size=sm]/card:p-3", className)}
      {...props}
    />
  )
}

export { Card, CardHeader, CardTitle, CardDescription, CardAction, CardContent, CardFooter }
