import type { BluetoothState } from "@/lib/api-types"

/**
 * Why Bluetooth cannot be used, and what to do about it, in plain words. Null while Bluetooth is fine (or still
 * being asked about). Shared by the Today card, the shell's notice and the menu bar view.
 */
export function bluetoothProblem(state: BluetoothState): { title: string; description: string } | null {
  switch (state) {
    case "poweredOff":
      return {
        title: "Bluetooth is off",
        description: "Turn Bluetooth on in Control Center or System Settings to connect your treadmill. Steps from your phone still count.",
      }
    case "unauthorized":
      return {
        title: "Tread may not use Bluetooth",
        description: "Allow it in System Settings → Privacy & Security → Bluetooth, then come back here. Tread needs it only to talk to your treadmill.",
      }
    case "unsupported":
      return {
        title: "This Mac has no Bluetooth LE",
        description: "Tread talks to treadmills over Bluetooth Low Energy, which this Mac does not have. Your history and phone steps still work.",
      }
    case "resetting":
      return { title: "Bluetooth is restarting", description: "macOS is restarting Bluetooth. Tread reconnects by itself when it is back." }
    default:
      return null
  }
}
