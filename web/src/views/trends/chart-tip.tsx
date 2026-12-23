import type { ReactNode } from "react"

export type TipRow = { key: string; label: ReactNode; value: ReactNode; swatch?: string }

/**
 * The hover card of every Trends chart, in the chart primitive's look (ChartTooltipContent): a title line, then
 * label and value rows with tabular figures. Written here because the primitive formats numbers with the Mac's
 * locale and knows nothing of steps, dates or units.
 */
export function ChartTip({ title, rows, note }: { title: ReactNode; rows: TipRow[]; note?: ReactNode }) {
  return (
    <div className="grid min-w-40 gap-1.5 rounded-lg border border-border/50 bg-background px-2.5 py-2 text-ui shadow-xl">
      <p className="font-medium">{title}</p>
      {rows.map((row) => (
        <div key={row.key} className="flex items-center gap-2">
          {row.swatch && <span aria-hidden className="size-2 shrink-0 rounded-[2px]" style={{ background: row.swatch }} />}
          <span className="flex-1 text-muted-foreground">{row.label}</span>
          <span className="tabular-nums">{row.value}</span>
        </div>
      ))}
      {note && <p className="text-caption text-muted-foreground">{note}</p>}
    </div>
  )
}
