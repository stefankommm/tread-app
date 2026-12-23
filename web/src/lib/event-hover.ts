/**
 * Cross-segment event hover without React renders.
 *
 * Hovering one chip/bar must highlight every segment of the same event (and,
 * in the gantt, dim the rest). Holding that in React state re-renders every
 * row on each pointer move, so instead the pointer handlers write DOM
 * attributes and CSS does the styling:
 *
 * - the container gets `data-hovering-event` while any event is hovered
 *   (used by the gantt to dim non-hovered bars);
 * - every element carrying `data-event-id={id}` of the hovered event gets
 *   `data-event-hovered` (used to highlight the full span).
 */
export function applyEventHover(container: HTMLElement | null, eventId: string | null) {
  if (!container) return
  container.querySelectorAll("[data-event-hovered]").forEach((el) => {
    el.removeAttribute("data-event-hovered")
  })
  if (eventId) {
    container.setAttribute("data-hovering-event", "")
    container.querySelectorAll(`[data-event-id="${CSS.escape(eventId)}"]`).forEach((el) => {
      el.setAttribute("data-event-hovered", "")
    })
  } else {
    container.removeAttribute("data-hovering-event")
  }
}
