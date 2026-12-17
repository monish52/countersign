// The demos sleep when nobody is using them. Opening this page wakes all three, so they are ready by the time you click.
// Each demo's own small icon is the test: it only loads once that demo's server is really answering.
const retryAfter = 10_000
const giveUpAfter = 5 * 60_000
const sleepsAfter = 15 * 60_000

function wake(line) {
  const started = Date.now()
  let done = false

  const say = (text, name) => {
    line.textContent = text
    line.className = `state ${name}`
  }
  const tick = setInterval(() => {
    const seconds = Math.round((Date.now() - started) / 1000)
    if (seconds >= 2) say(`Waking up, ${seconds} s. This can take a minute or two.`, 'waking')
  }, 1000)

  const finish = (text, name) => {
    if (done) return
    done = true
    clearInterval(tick)
    say(text, name)
  }
  const ask = () => {
    if (done) return
    if (Date.now() - started > giveUpAfter) return finish('Not answering yet. Open it to try again.', 'late')
    const icon = new Image()
    icon.onload = () => finish('Ready', 'ready')
    icon.src = `${line.dataset.wake}/favicon.svg?${Date.now()}`
    setTimeout(ask, retryAfter)
  }
  ask()
}

const lines = [...document.querySelectorAll('[data-wake]')]
let last = 0
function wakeAll() {
  if (document.hidden || Date.now() - last < sleepsAfter) return
  last = Date.now()
  lines.forEach(wake)
}
wakeAll()
// Someone who comes back to this tab later finds the demos awake again.
document.addEventListener('visibilitychange', wakeAll)
