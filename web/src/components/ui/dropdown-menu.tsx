import * as React from "react"
import { Menu as MenuPrimitive } from "@base-ui/react/menu"

import { cn } from "@/lib/utils"
import { ChevronRight, Check } from "lucide-react"

/*
 * Calm menus (Siteplane's menu): a rounded-lg popup with the floating
 * shadow and no ring, 32px rows (40px on touch) with a 4% highlight, group
 * labels at 400 in muted, and one icon slot: once any row leads with an
 * icon, every row's label starts where the iconed rows' labels do.
 * ContextMenu shares these recipes.
 *
 *   <DropdownMenuContent>
 *     <DropdownMenuHeader title={event.name} description="St 18. 11. · 08:00–18:00" />
 *     <DropdownMenuItem>
 *       <CalendarClock />
 *       <span className="flex min-w-0 flex-col">
 *         <Trans>Reservation</Trans>
 *         <DropdownMenuItemDescription><Trans>Holds the rooms until the hold date</Trans></DropdownMenuItemDescription>
 *       </span>
 *     </DropdownMenuItem>
 *   </DropdownMenuContent>
 */
export const menuPopupClass =
  "z-50 max-h-(--available-height) max-w-[min(20rem,calc(100vw-1rem))] origin-(--transform-origin) overflow-x-hidden overflow-y-auto rounded-lg bg-popover p-1 text-popover-foreground shadow-floating-md duration-150 outline-none data-[side=bottom]:slide-in-from-top-2 data-[side=inline-end]:slide-in-from-left-2 data-[side=inline-start]:slide-in-from-right-2 data-[side=left]:slide-in-from-right-2 data-[side=right]:slide-in-from-left-2 data-[side=top]:slide-in-from-bottom-2 data-open:animate-in data-open:fade-in-0 data-open:zoom-in-95 data-closed:animate-out data-closed:duration-100 data-closed:fade-out-0 data-closed:zoom-out-95 [&:has([data-slot$=item]>svg)_[data-slot$=item]:not(:has(>svg))]:ps-8"

export const menuRowClass =
  "relative flex min-h-8 cursor-default items-center gap-2 rounded-md px-2 py-1.5 text-body outline-hidden select-none focus:bg-foreground/[0.04] dark:focus:bg-white/[0.06] pointer-coarse:min-h-10 pointer-coarse:text-body-lg data-inset:ps-8 data-disabled:pointer-events-none data-disabled:opacity-50 [&_svg]:pointer-events-none [&_svg]:shrink-0 [&_svg:not([class*='size-'])]:size-4"

function DropdownMenu({ ...props }: MenuPrimitive.Root.Props) {
  return <MenuPrimitive.Root data-slot="dropdown-menu" {...props} />
}

function DropdownMenuPortal({ ...props }: MenuPrimitive.Portal.Props) {
  return <MenuPrimitive.Portal data-slot="dropdown-menu-portal" {...props} />
}

function DropdownMenuTrigger({ ...props }: MenuPrimitive.Trigger.Props) {
  return <MenuPrimitive.Trigger data-slot="dropdown-menu-trigger" {...props} />
}

/**
 * The menu's box. As wide as its items (DSQ-04: it was the trigger's width,
 * so a 27px kebab got a 144px menu and Slovak labels ran to two or three
 * lines), never narrower than the trigger or 8rem, never wider than 20rem or
 * the screen. A caller's `w-*` / `min-w-*` still wins.
 *
 * `anchor`: a menu with no Trigger, opened by the caller at a point (a
 * right-click on a calendar chip): a virtual element or an element.
 * `positionerClassName`: the layer, for a menu opened from a surface that
 * sits above z-50 (a sheet or a dialog).
 */
function DropdownMenuContent({
  align = "start",
  alignOffset = 0,
  side = "bottom",
  sideOffset = 4,
  anchor,
  collisionPadding,
  positionerClassName,
  className,
  ...props
}: MenuPrimitive.Popup.Props &
  Pick<
    MenuPrimitive.Positioner.Props,
    "align" | "alignOffset" | "side" | "sideOffset" | "anchor" | "collisionPadding"
  > & { positionerClassName?: string }) {
  return (
    <MenuPrimitive.Portal>
      <MenuPrimitive.Positioner
        positionMethod="fixed"
        className={cn("isolate z-50 outline-none", positionerClassName)}
        align={align}
        alignOffset={alignOffset}
        side={side}
        sideOffset={sideOffset}
        anchor={anchor}
        collisionPadding={collisionPadding}
      >
        <MenuPrimitive.Popup
          data-slot="dropdown-menu-content"
          className={cn(menuPopupClass, "w-max min-w-[max(var(--anchor-width),--spacing(32))] data-closed:overflow-hidden", className)}
          {...props}
        />
      </MenuPrimitive.Positioner>
    </MenuPrimitive.Portal>
  )
}

function DropdownMenuGroup({ ...props }: MenuPrimitive.Group.Props) {
  return <MenuPrimitive.Group data-slot="dropdown-menu-group" {...props} />
}

function DropdownMenuLabel({
  className,
  inset,
  ...props
}: MenuPrimitive.GroupLabel.Props & {
  inset?: boolean
}) {
  return (
    <MenuPrimitive.GroupLabel
      data-slot="dropdown-menu-label"
      data-inset={inset}
      className={cn(
        "px-2 pt-1.5 pb-0.5 text-caption font-normal text-muted-foreground data-inset:ps-8",
        className
      )}
      {...props}
    />
  )
}

function DropdownMenuItem({
  className,
  inset,
  variant = "default",
  ...props
}: MenuPrimitive.Item.Props & {
  inset?: boolean
  variant?: "default" | "destructive"
}) {
  return (
    <MenuPrimitive.Item
      data-slot="dropdown-menu-item"
      data-inset={inset}
      data-variant={variant}
      className={cn(
        "group/dropdown-menu-item", menuRowClass, "data-[variant=destructive]:text-destructive data-[variant=destructive]:focus:bg-destructive/10 data-[variant=destructive]:focus:text-destructive dark:data-[variant=destructive]:focus:bg-destructive/20 data-[variant=destructive]:*:[svg]:text-destructive",
        className
      )}
      {...props}
    />
  )
}

function DropdownMenuSub({ ...props }: MenuPrimitive.SubmenuRoot.Props) {
  return <MenuPrimitive.SubmenuRoot data-slot="dropdown-menu-sub" {...props} />
}

function DropdownMenuSubTrigger({
  className,
  inset,
  trailing,
  children,
  ...props
}: MenuPrimitive.SubmenuTrigger.Props & {
  inset?: boolean
  /** A muted hint before the chevron: the submenu's current value ("Reservation", a colour dot). */
  trailing?: React.ReactNode
}) {
  return (
    <MenuPrimitive.SubmenuTrigger
      data-slot="dropdown-menu-sub-trigger"
      data-inset={inset}
      className={cn(
        menuRowClass, "data-popup-open:bg-foreground/[0.04] dark:data-popup-open:bg-white/[0.06]",
        className
      )}
      {...props}
    >
      {children}
      {trailing != null && (
        <span className="ml-auto flex items-center gap-1.5 pl-4 text-body text-muted-foreground">{trailing}</span>
      )}
      <ChevronRight className={trailing != null ? "ml-1" : "ml-auto"} />
    </MenuPrimitive.SubmenuTrigger>
  )
}

function DropdownMenuSubContent({
  align = "start",
  alignOffset = -3,
  side = "right",
  sideOffset = 0,
  className,
  ...props
}: React.ComponentProps<typeof DropdownMenuContent>) {
  return (
    <DropdownMenuContent
      data-slot="dropdown-menu-sub-content"
      className={cn("w-auto min-w-32", className)}
      align={align}
      alignOffset={alignOffset}
      side={side}
      sideOffset={sideOffset}
      {...props}
    />
  )
}

function DropdownMenuCheckboxItem({
  className,
  children,
  checked,
  inset,
  ...props
}: MenuPrimitive.CheckboxItem.Props & {
  inset?: boolean
}) {
  return (
    <MenuPrimitive.CheckboxItem
      data-slot="dropdown-menu-checkbox-item"
      data-inset={inset}
      className={cn(
        menuRowClass, "pe-8",
        className
      )}
      checked={checked}
      {...props}
    >
      <span
        className="pointer-events-none absolute right-2 flex items-center justify-center"
        data-slot="dropdown-menu-checkbox-item-indicator"
      >
        <MenuPrimitive.CheckboxItemIndicator>
          <Check
          />
        </MenuPrimitive.CheckboxItemIndicator>
      </span>
      {children}
    </MenuPrimitive.CheckboxItem>
  )
}

function DropdownMenuRadioGroup({ ...props }: MenuPrimitive.RadioGroup.Props) {
  return (
    <MenuPrimitive.RadioGroup
      data-slot="dropdown-menu-radio-group"
      {...props}
    />
  )
}

function DropdownMenuRadioItem({
  className,
  children,
  inset,
  ...props
}: MenuPrimitive.RadioItem.Props & {
  inset?: boolean
}) {
  return (
    <MenuPrimitive.RadioItem
      data-slot="dropdown-menu-radio-item"
      data-inset={inset}
      className={cn(
        menuRowClass, "pe-8",
        className
      )}
      {...props}
    >
      <span
        className="pointer-events-none absolute right-2 flex items-center justify-center"
        data-slot="dropdown-menu-radio-item-indicator"
      >
        <MenuPrimitive.RadioItemIndicator>
          <Check
          />
        </MenuPrimitive.RadioItemIndicator>
      </span>
      {children}
    </MenuPrimitive.RadioItem>
  )
}

function DropdownMenuSeparator({
  className,
  ...props
}: MenuPrimitive.Separator.Props) {
  return (
    <MenuPrimitive.Separator
      data-slot="dropdown-menu-separator"
      className={cn("-mx-1 my-1 h-(--hairline) bg-border", className)}
      {...props}
    />
  )
}

function DropdownMenuShortcut({
  className,
  ...props
}: React.ComponentProps<"span">) {
  return (
    <span
      data-slot="dropdown-menu-shortcut"
      className={cn(
        "ms-auto text-caption text-muted-foreground",
        className
      )}
      {...props}
    />
  )
}

/** A muted line under a row's label: put both in one `<span className="flex min-w-0 flex-col">`. */
function DropdownMenuItemDescription({ className, ...props }: React.ComponentProps<"span">) {
  return <span data-slot="dropdown-menu-item-description" className={cn("text-ui text-muted-foreground", className)} {...props} />
}

/** What the menu is about, over a hairline: a 500 title (one line) and a muted line ("St 18. 11. · 08:00–18:00"). */
function DropdownMenuHeader({
  title,
  description,
  className,
  ...props
}: Omit<React.ComponentProps<"div">, "title"> & { title: React.ReactNode; description?: React.ReactNode }) {
  return (
    <div data-slot="dropdown-menu-header" className={cn("-mx-1 -mt-1 mb-1 flex min-w-0 flex-col border-b px-2.5 py-2", className)} {...props}>
      <span className="truncate text-body font-medium">{title}</span>
      {description != null && <span className="truncate text-ui text-muted-foreground">{description}</span>}
    </div>
  )
}

export {
  DropdownMenu,
  DropdownMenuHeader,
  DropdownMenuItemDescription,
  DropdownMenuPortal,
  DropdownMenuTrigger,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuLabel,
  DropdownMenuItem,
  DropdownMenuCheckboxItem,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSeparator,
  DropdownMenuShortcut,
  DropdownMenuSub,
  DropdownMenuSubTrigger,
  DropdownMenuSubContent,
}
