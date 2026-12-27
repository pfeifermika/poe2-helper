// Verbindet die App mit dem Temple Solver: Bild vom Spiel rein, Plan für diesen Zug raus.
import { imageData, loadTemplates, bestMatch, readLayout } from './solver/capture-match.mjs'
import { locateBoard, pathConflicts, raisedByMedallion, readGround, readTier } from './solver/capture-board.mjs'
import { readTrays } from './solver/capture-trays.mjs'
import { applyCapture } from './solver/capture-state.mjs'
import { decodeLayout, encodeLayout } from './solver/blueprint.mjs'
import { atlasRules, atziriDoor, markSpentUpgrades, place, reachable, royalAtRisk } from './solver/engine.mjs'
import { biomes, rooms } from './solver/rooms.mjs'
import { initial, planTurn, restore, roomMedallions } from './solver/state.mjs'
import { isMatch, layoutOf, roomsIn } from './solver/target.mjs'

const goals = {
  Atziri: { rush: true },
  Smithy: { smithies: true },
  Snake: {},
  Layout: { custom: true },
}

let templates
let capture

async function readAsset(path) {
  const response = await fetch(path.replace('./assets/', './solver/assets/'))
  if (!response.ok) throw new Error(path)
  const bitmap = await createImageBitmap(await response.blob())
  const context = new OffscreenCanvas(bitmap.width, bitmap.height).getContext('2d')
  context.drawImage(bitmap, 0, 0)
  return imageData(context.getImageData(0, 0, bitmap.width, bitmap.height))
}

// Die App liefert Blau, Grün, Rot und ein ungenutztes Byte
async function readShot(width, height) {
  const response = await fetch('./shot?' + performance.now())
  const data = new Uint8ClampedArray(await response.arrayBuffer())
  for (let i = 0; i < data.length; i += 4) {
    const blue = data[i]
    data[i] = data[i + 2]
    data[i + 2] = blue
    data[i + 3] = 255
  }
  return imageData({ width, height, data })
}

// Die roten Linien vom Generator sind manchmal einen Hauch zu hell, um als Path zu zählen
function readPoweredPath(image, { x, y, dx, dy }, i) {
  const { g, w, h, pixels } = image
  const cx = x + ((i % 9) - Math.floor(i / 9)) * dx
  const cy = y + ((i % 9) + Math.floor(i / 9)) * dy
  for (let row = Math.max(0, Math.round(cy - dy / 2)); row <= Math.min(h - 1, cy + dy / 2); row++)
    for (let col = Math.max(0, Math.round(cx - dx / 2)); col <= Math.min(w - 1, cx + dx / 2); col++) {
      const k = row * w + col
      const red = pixels[k * 4]
      const green = pixels[k * 4 + 1]
      if (red > 40 && red > green * 1.8) g[k] = Math.min(g[k], green)
    }
  return readGround(image, cx, cy, dx, dy)
}

function recognize(image) {
  const geometry = locateBoard(image, templates, bestMatch)
  if (!geometry) return null
  const { board, uncertain, hidden } = readLayout(image, geometry, templates, readGround, readTier, raisedByMedallion)
  const unclear = uncertain.filter((i) => {
    if (Object.hasOwn(board, i)) return true
    const path = readPoweredPath(image, geometry, i)
    if (path) board[i] = path
    return !path
  })
  const { hand, inventory } = readTrays(image, geometry, templates, bestMatch)
  // Wo eine Path-Karte nicht anliegen darf, war der Path vorher ein Raum
  for (const i of Object.keys(pathConflicts(image, geometry, board, hand)))
    if (board[i]?.id === 'path') board[i].converted = true
  return { geometry, board, unclear, isCovered: hidden.length > 0, hand, inventory }
}

function previousState(saved) {
  try {
    return restore(saved)
  } catch {
    return initial()
  }
}

function describe(before, after) {
  const seen = reachable(before)
  const changes = []
  const now = reachable(after)
  if (now.has(atziriDoor) && !seen.has(atziriDoor)) changes.push('Atziri erreichbar')
  const boss = after.findIndex((c) => c?.id === 'architect')
  if (now.has(boss) && !seen.has(boss)) changes.push('Architect erreichbar')
  const names = new Set()
  after.forEach((c, i) => {
    if (!c || c.id === 'path' || (c.t === before[i]?.t && c.id === before[i]?.id)) return
    if (before[i] ? true : c.t > 1) names.add(`${rooms[c.id].name} wird T${c.t}`)
  })
  return [...changes, ...names].join(', ')
}

function plan({ goal, layout, saved, hasProgress, hasAllPoints, fixes }) {
  const cards = capture.hand?.items ?? []
  const cardAreas = capture.hand?.positions ?? []
  const medals = capture.inventory?.items ?? []
  const medalAreas = (capture.inventory?.positions ?? []).map((area) => ({ ...area, isMedallion: true }))
  // Nur was erkannt ist, der Rest bekommt ein Fragezeichen
  const usable = cards.flatMap((card, n) => (card && card.id !== 'sacrificial' ? [n] : []))
  const held = medals.flatMap((item, n) => (item ? [n] : []))

  const board = { ...capture.board }
  for (const [i, id] of Object.entries(fixes ?? {})) board[i] = id ? { id, mask: 15 } : null

  const before = {
    ...previousState(saved),
    rush: false,
    smithies: false,
    custom: false,
    recovering: false,
    encounter: null,
    run: null,
    pending: null,
    atlasReady: hasAllPoints,
    progress: hasProgress,
    layout: layout ?? '',
    ...goals[goal],
  }
  const state = applyCapture(before, {
    board,
    hand: usable.map((n) => cards[n]),
    inventory: held.map((n) => medals[n]),
  })
  if (state === before) return { isFound: false }

  const unclear = capture.unclear.filter((i) => !Object.hasOwn(fixes ?? {}, i))
  const answer = {
    isFound: true,
    geometry: capture.geometry,
    steps: [],
    medallions: [],
    reroll: null,
    unclear,
    unclearCards: [
      ...cardAreas.filter((_, n) => !cards[n]),
      ...medalAreas.filter((_, n) => !medals[n]),
    ],
    isCovered: capture.isCovered,
    hasCards: usable.length > 0,
    isRoyalAtRisk: false,
    missing: [],
    saved: JSON.stringify({ ...state, hand: [], inventory: [], encounter: null }),
  }
  // Ein Plan mit einem unbekannten Feld wäre falsch
  if (capture.isCovered || unclear.some((i) => !Object.hasOwn(capture.board, i) && !state.board[i])) return answer

  const result = planTurn(state)
  const { cap } = atlasRules(state)
  let current = markSpentUpgrades(state.board)
  const steps = result.moves.map(({ index, i }) => {
    const card = result.cards[index]
    const next = place(current, i, card, cap)
    const step = {
      tile: i,
      name: rooms[card.id].name,
      from: card.source ? medalAreas[held[card.source - 1]] : cardAreas[usable[index]],
      effect: describe(current, next),
    }
    current = next
    return step
  })

  const medallions = result.spend
    .filter(({ n }) => ['upgrade', 'lock'].includes(state.inventory[n]))
    .map(({ n, i }) => ({ tile: i, kind: state.inventory[n], from: medalAreas[held[n]] }))
  for (const { item, i } of roomMedallions(state, result))
    medallions.push({ tile: i, kind: item, from: medalAreas[held[state.inventory.indexOf(item)]] })

  const target = layoutOf(state)
  return {
    ...answer,
    steps,
    medallions,
    reroll: result.reroll ? medalAreas[held[state.inventory.indexOf('reroll')]] : null,
    isRoyalAtRisk: royalAtRisk(result.board),
    missing: target ? roomsIn(target).filter((i) => !isMatch(target[i], result.board[i])) : [],
  }
}

const actions = {
  async read(request) {
    templates ??= await loadTemplates(readAsset)
    capture = recognize(await readShot(request.width, request.height))
    return capture ? plan(request) : { isFound: false }
  },
  plan: (request) => (capture ? plan(request) : { isFound: false }),
  layout({ text }) {
    const { cells } = decodeLayout(text)
    return { layout: cells ? encodeLayout(cells) : null }
  },
}

export async function run(request) {
  return actions[request.action](request)
}

const app = globalThis.chrome?.webview
app?.addEventListener('message', async ({ data }) => {
  try {
    app.postMessage({ id: data.id, answer: await run(data) })
  } catch (error) {
    app.postMessage({ id: data.id, error: String(error?.stack ?? error) })
  }
})
const names = Object.entries(rooms).filter(([id]) => id !== 'sacrificial' && !biomes.includes(id))
app?.postMessage({ id: 0, answer: names.map(([id, { name }]) => ({ id, name })) })
