/**
 * XMLHttpRequest for the mock: requests to /api go through the mocked fetch, after upload progress events spread
 * over about a second, so the Apple Health upload (views/settings/upload.ts) can be seen in every state.
 */
export function installMockXhr() {
  const Real = window.XMLHttpRequest
  class MockXhr extends Real {
    private target = ""
    private verb = "GET"
    private headers: Record<string, string> = {}

    open(method: string, url: string | URL, ...rest: [boolean?, string?, string?]) {
      this.verb = method
      this.target = String(url)
      super.open(method, url, rest[0] ?? true, rest[1], rest[2])
    }

    setRequestHeader(name: string, value: string) {
      this.headers[name] = value
      super.setRequestHeader(name, value)
    }

    send(body?: Document | XMLHttpRequestBodyInit | null) {
      const url = new URL(this.target, location.href)
      if (url.origin !== location.origin || !url.pathname.startsWith("/api/")) return super.send(body)
      const file = body instanceof FormData ? body.get("file") : null
      const total = file instanceof File ? Math.max(file.size, 1) : 1
      const steps = 8
      let step = 0
      const tick = () => {
        step++
        this.upload.dispatchEvent(new ProgressEvent("progress", { lengthComputable: true, loaded: (total * step) / steps, total }))
        if (step < steps) return void setTimeout(tick, 140)
        this.upload.dispatchEvent(new ProgressEvent("load"))
        window
          .fetch(url, { method: this.verb, headers: this.headers, body: body as BodyInit })
          .then(async (response) => {
            const text = await response.text()
            Object.defineProperties(this, {
              readyState: { value: 4 },
              status: { value: response.status },
              responseText: { value: text },
              response: { value: text },
            })
            this.dispatchEvent(new ProgressEvent("load"))
          })
          .catch(() => this.dispatchEvent(new ProgressEvent("error")))
      }
      setTimeout(tick, 140)
    }
  }
  window.XMLHttpRequest = MockXhr
}
