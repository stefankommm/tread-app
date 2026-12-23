import type { ProfileSource } from "@/lib/api-types"

/** Where a profile value comes from, in a few quiet words; null when saying it does not help. */
export function sourceWords(source: ProfileSource): string | null {
  if (source === "user") return "Yours"
  if (source === "driver") return "From the driver"
  if (source === "device") return "As the treadmill reports it"
  return null
}

/** The product's name and the model under it, without saying one twice: "UREVO Spacewalk E3S · URTM028". */
export function productLine(productName: string, model: string | null, name: string): string {
  const parts = [productName !== name ? productName : null, model && !productName.includes(model) ? model : null]
  return parts.filter(Boolean).join(" · ")
}
