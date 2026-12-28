// Verbindet die App mit dem Temple Solver: Bild vom Spiel rein, Plan für diesen Zug raus.
import { imageData, loadTemplates, bestMatch, readLayout } from './solver/capture-match.mjs'
import { locateBoard, pathConflicts, raisedByMedallion, readGround, readTier } from './solver/capture-board.mjs'
import { readTrays } from './solver/capture-trays.mjs'
import { applyCapture } from './solver/capture-state.mjs'
import { decodeLayout, encodeLayout } from './solver/blueprint.mjs'
import { newEncounter, planEncounter } from './solver/encounters.mjs'
import {
  adj,
  atlasRules,
  atziriDoor,
  blocksGrowth,
  eligible,
  growthTiles,
  linked,
  lootValue,
  markSpentUpgrades,
  options,
  place,
  reachable,
  royalAtRisk,
  totals,
} from './solver/engine.mjs'
import { biomes, restricted, rooms } from './solver/rooms.mjs'
import { bossRoute, doorsNeed } from './solver/rush.mjs'
import { initial, planTurn, restore, roomMedallions } from './solver/state.mjs'
import { isMatch, layoutOf, roomsIn } from './solver/target.mjs'

const goals = {
  Atziri: { rush: true },
  Smithy: { smithies: true },
  Snake: {},
  Layout: { custom: true },
}

// Wie sie im Spiel heißen, wo der Solver eigene Namen hat
const gameNames = {
  reward: 'Kishara’s Vault',
  gems: 'Vault of Reverence',
  augments: 'Jiquani’s Vault',
  tablets: 'Tablet Research Vault',
}
const nameOf = (id) => gameNames[id] ?? rooms[id].name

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

// Der Solver gibt für Belohnungen vom Architect nur leere Karten zurück. Als Sacrifice Room getarnt bleiben ihre Plätze erhalten.
function readCards(image, geometry) {
  const disguised = templates.map((t) => (restricted.includes(t.id) ? { ...t, id: 'sacrificial' } : t))
  const { hand, inventory } = readTrays(image, geometry, disguised, bestMatch)
  const types = templates.filter((t) => t.kind === 'room').map((t) => ({ ...t, pts: t.smoothed }))
  hand?.items.forEach((card, n) => {
    if (card?.id !== 'sacrificial') return
    const { x, y, size } = hand.positions[n]
    const dx = size / 2.2
    const [name] = bestMatch(image, types, x, y, [0.74, 0.8, 0.86, 0.92, 0.98].map((r) => r * dx), Math.ceil(dx * 0.1))
    card.id = types.find((t) => t.name === name).id
  })
  return { hand, inventory }
}

// Felder, die das Spiel für die ausgewählte Karte grün färbt
function readSlots({ w, h, pixels }, { x, y, dx, dy }, board) {
  const slots = []
  for (let i = 0; i < 81; i++) {
    if (board[i] !== null) continue
    const cx = x + ((i % 9) - Math.floor(i / 9)) * dx
    const cy = y + ((i % 9) + Math.floor(i / 9)) * dy
    let green = 0
    let count = 0
    for (let row = Math.max(0, Math.ceil(cy - dy)); row <= Math.min(h - 1, cy + dy); row++)
      for (let col = Math.max(0, Math.ceil(cx - dx)); col <= Math.min(w - 1, cx + dx); col++) {
        if (Math.abs(col - cx) / dx + Math.abs(row - cy) / dy > 0.94) continue
        const k = 4 * (row * w + col)
        if (pixels[k + 1] > pixels[k] + 6 && pixels[k + 1] > pixels[k + 2] + 7) green++
        count++
      }
    if (green > count * 0.06) slots.push(i)
  }
  return slots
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
  const { hand, inventory } = readCards(image, geometry)
  // Wo eine Path-Karte nicht anliegen darf, war der Path vorher ein Raum
  for (const i of Object.keys(pathConflicts(image, geometry, board, hand)))
    if (board[i]?.id === 'path') board[i].converted = true
  return { geometry, board, unclear, isCovered: hidden.length > 0, hand, inventory, slots: readSlots(image, geometry, board) }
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
  for (const [id, name] of [['architect', 'Architect'], ['access', 'Royal Access']]) {
    const i = after.findIndex((c) => c?.id === id)
    if (now.has(i) && !seen.has(i)) changes.push(name + ' erreichbar')
  }
  const names = new Set()
  after.forEach((c, i) => {
    if (!c || c.id === 'path' || (c.t === before[i]?.t && c.id === before[i]?.id)) return
    if (before[i] ? true : c.t > 1) names.add(`${rooms[c.id].name} wird T${c.t}`)
  })
  return [...changes, ...names].join(', ')
}

// Hier taucht der Architect auf: B2 bis D4 und F2 bis H4. Das Feld und seine vier Nachbarn müssen leer sein.
const architectTiles = [1, 2, 3].flatMap((row) => [1, 2, 3, 5, 6, 7].map((column) => row * 9 + column))
const keepsAway = 'Hält den Architect fern'

const pathsOf = (board) => [...reachable(board)].filter((i) => board[i].id === 'path')

// Wie viele Schritte der Architect nach dem nächsten Umzug im Schnitt von den Paths weg ist, Infinity ohne freies Feld.
// Sein jetziges Feld wird dabei frei.
function architectDistance(board, paths) {
  const isFree = (i) => !board[i] || board[i].id === 'architect'
  const steps = architectTiles
    .filter((i) => isFree(i) && adj[i].every(isFree))
    .map((i) => Math.min(...paths.map((j) => Math.abs((i % 9) - (j % 9)) + Math.abs(Math.floor(i / 9) - Math.floor(j / 9)))))
  return steps.length ? steps.reduce((sum, n) => sum + n, 0) / steps.length : Infinity
}

// Nach einem Lauf fallen zuerst Enden weg. Auf dem Weg zu Atziri lässt der Solver übrige Räume liegen,
// als Enden neben dem Weg fangen sie Verluste ab.
function findBuffers(start, cards, skipped, rules) {
  const route = bossRoute(start)
  if (!route.tiles.length) return []
  const paths = pathsOf(start)
  // Zwei Spymaster bringen sich um, der Sacrificial Chamber geht nur einmal
  let left = skipped.filter((n) => !['path', 'spymaster', 'sacrifice'].includes(cards[n].id))
  let board = start
  const moves = []
  while (left.length) {
    const active = reachable(board)
    const open = growthTiles(board, active)
    const distance = architectDistance(board, paths)
    let best
    for (const [i, near] of options(board, active)) {
      if (i === atziriDoor || route.tiles.includes(i)) continue
      for (const index of left) {
        if (!eligible(board, i, cards[index], near, active)) continue
        const next = place(board, i, cards[index], rules.cap)
        const connected = reachable(next)
        if (!connected.has(i) || [...active].some((j) => !connected.has(j))) continue
        if (royalAtRisk(next, connected) || blocksGrowth(next, open) || doorsNeed(next) > doorsNeed(board)) continue
        const after = bossRoute(next)
        if (after.cost > route.cost || (after.detour && !route.detour)) continue
        const closer = Number.isFinite(distance) ? Math.max(-1, distance - architectDistance(next, paths)) : 0
        const score =
          1000 * Number(linked(next, i).length === 1) + 2000 * closer + lootValue(totals(next, connected, rules))
        if (!best || score > best.score) best = { score, index, i, board: next, closer }
      }
    }
    if (!best) break
    moves.push({ index: best.index, i: best.i, effect: best.closer > 0 ? keepsAway : 'Schützt den Weg' })
    board = best.board
    left = left.filter((n) => n !== best.index)
  }
  return moves
}

function plan({ goal, layout, saved, hasProgress, hasAllPoints, fixes }) {
  const cards = capture.hand?.items ?? []
  const cardAreas = capture.hand?.positions ?? []
  const medals = capture.inventory?.items ?? []
  const medalAreas = (capture.inventory?.positions ?? []).map((area) => ({ ...area, isMedallion: true }))
  // Nur was erkannt ist, der Rest bekommt ein Fragezeichen
  const rewards = cards.flatMap((card, n) => (restricted.includes(card?.id) ? [n] : []))
  const usable = cards.flatMap((card, n) => (card && card.id !== 'sacrificial' && !rewards.includes(n) ? [n] : []))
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
    cards: cardAreas,
    steps: [],
    medallions: [],
    reroll: null,
    unclear,
    unclearCards: [
      ...cardAreas.filter((_, n) => !cards[n]),
      ...medalAreas.filter((_, n) => !medals[n]),
    ],
    isCovered: capture.isCovered,
    hasCards: usable.length + rewards.length > 0,
    needsSlots: false,
    hasRewards: rewards.length > 0,
    isRoyalAtRisk: false,
    missing: [],
    saved: JSON.stringify({ ...state, hand: [], inventory: [], encounter: null }),
  }
  // Ein Plan mit einem unbekannten Feld wäre falsch
  if (capture.isCovered || unclear.some((i) => !Object.hasOwn(capture.board, i) && !state.board[i])) return answer

  if (rewards.length) return { ...answer, ...planRewards(state, rewards.map((n) => ({ id: cards[n].id, area: cardAreas[n] }))) }

  const result = planTurn(state)
  const rules = atlasRules(state)
  let current = markSpentUpgrades(state.board)
  const planned = result.moves.reduce((b, { index, i }) => place(b, i, result.cards[index], rules.cap), current)
  // Beim Neuwürfeln kommen für die übrigen Karten andere
  const buffers = state.rush && !result.reroll ? findBuffers(planned, result.cards, result.skipped, rules) : []
  const steps = [...result.moves, ...buffers].map((move) => {
    const { index, i } = move
    const card = result.cards[index]
    const next = place(current, i, card, rules.cap)
    const step = {
      tile: i,
      name: nameOf(card.id),
      from: card.source ? medalAreas[held[card.source - 1]] : cardAreas[usable[index]],
      effect: describe(current, next) || (move.effect ?? ''),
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

// Belohnungen, die sonst verfallen, sperren Felder, auf denen der Architect weit weg vom Weg landen würde
function findBlockers(start, rewards, moves, paths) {
  const left = rewards.flatMap(({ id }, index) => (id !== 'access' && !moves.some((m) => m.index === index) ? [index] : []))
  const blockers = []
  let board = start
  while (left.length) {
    const card = { id: rewards[left[0]].id, t: 1, mask: 15 }
    let best = { distance: architectDistance(board, paths) }
    for (const i of capture.slots) {
      if (board[i]) continue
      const next = board.slice()
      next[i] = card
      const distance = architectDistance(next, paths)
      if (distance >= best.distance || royalAtRisk(next) || bossRoute(next).cost > bossRoute(board).cost) continue
      best = { distance, i, board: next }
    }
    if (!best.board) break
    blockers.push({ index: left.shift(), i: best.i, card, effect: keepsAway })
    board = best.board
  }
  return blockers
}

function planRewards(state, rewards) {
  if (!capture.slots.length) return { needsSlots: true }
  const cards = rewards.map(({ id }) => ({ id }))
  const planOn = (tiles) => planEncounter({ ...state, encounter: { ...newEncounter('console', true), cards, tiles } })
  const paths = pathsOf(state.board)
  let result = planOn(capture.slots)
  if (state.rush) {
    // Was den Architect weiter weg treibt, liegt nur dort, wenn der Plan sonst schlechter wäre
    const distance = architectDistance(state.board, paths)
    const isFine = (i) => architectDistance(Object.assign(state.board.slice(), { [i]: { id: 'reward', t: 1 } }), paths) <= distance
    const other = planOn(capture.slots.filter(isFine))
    const isAsGood = other.moves.length >= result.moves.length && bossRoute(other.board).cost <= bossRoute(result.board).cost
    if (isAsGood) result = other
  }
  const { board, moves } = result
  const current = state.board.slice()
  const blockers = state.rush ? findBlockers(board, rewards, moves, paths) : []
  const steps = [...moves, ...blockers].map(({ index, i, card, effect }) => {
    const before = current.slice()
    current[i] = card
    return { tile: i, name: nameOf(card.id), from: rewards[index].area, effect: describe(before, current) || (effect ?? '') }
  })
  return { steps, isRoyalAtRisk: royalAtRisk(current) }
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
app?.postMessage({ id: 0, answer: names.map(([id]) => ({ id, name: nameOf(id) })) })
