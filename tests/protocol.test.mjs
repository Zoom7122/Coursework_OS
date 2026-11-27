import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { mkdtemp, readFile, rm } from 'node:fs/promises'
import { createServer } from 'node:net'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { after, before, test } from 'node:test'
import { setTimeout as delay } from 'node:timers/promises'

const projectRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const serverDll = join(projectRoot, 'bin/Debug/net10.0/MessagingServer.dll')
const password = process.env.WS_TEST_PASSWORD
const peers = new Set()
let serverProcess
let serverDirectory
let wsUrl

/** Reserves an available local port for the test server. */
async function findPort() {
  const listener = createServer()
  await new Promise((resolvePromise, reject) => {
    listener.once('error', reject)
    listener.listen(0, '127.0.0.1', resolvePromise)
  })
  const port = listener.address().port
  await new Promise(resolvePromise => listener.close(resolvePromise))
  return port
}

/** Waits until the locally started server accepts HTTP requests. */
async function waitForServer(url) {
  for (let attempt = 0; attempt < 100; attempt++) {
    if (serverProcess.exitCode !== null) throw new Error('Test server exited before startup.')
    try {
      if ((await fetch(url)).ok) return
    } catch {
      // The server may still be starting.
    }
    await delay(100)
  }
  throw new Error('Test server did not start in time.')
}

/** Awaits an event with a timeout to avoid hanging the test suite. */
function waitForEvent(target, name) {
  return new Promise((resolvePromise, reject) => {
    const timer = setTimeout(() => {
      target.removeEventListener(name, onEvent)
      reject(new Error(`Timed out waiting for ${name}.`))
    }, 5000)
    /** Completes the wait when the requested event arrives. */
    function onEvent(event) {
      clearTimeout(timer)
      resolvePromise(event)
    }
    target.addEventListener(name, onEvent, { once: true })
  })
}

/** Bounds the time spent waiting for a previously registered event. */
async function withTimeout(promise) {
  let timer
  try {
    return await Promise.race([
      promise,
      new Promise((_, reject) => { timer = setTimeout(() => reject(new Error('Timed out waiting for close.')), 5000) }),
    ])
  } finally {
    clearTimeout(timer)
  }
}

/** Captures protocol messages and close events from a real WebSocket client. */
class Peer {
  constructor() {
    this.socket = new WebSocket(wsUrl)
    this.messages = []
    this.socket.addEventListener('message', event => this.messages.push(event.data))
    this.closed = new Promise(resolvePromise => this.socket.addEventListener('close', resolvePromise, { once: true }))
    peers.add(this)
  }

  /** Waits for the WebSocket handshake. */
  async open() {
    await waitForEvent(this.socket, 'open')
    return this
  }

  /** Sends a versioned command and returns its request identifier. */
  send(type, payload = {}, overrides = {}) {
    const requestId = randomUUID()
    this.socket.send(JSON.stringify({ version: 1, type, requestId, payload, ...overrides }))
    return requestId
  }

  /** Receives the next server message, including messages queued before this call. */
  async receive() {
    if (this.messages.length === 0) await waitForEvent(this.socket, 'message')
    return JSON.parse(this.messages.shift())
  }

  /** Requests a normal server-driven close and waits for the close frame. */
  async disconnect() {
    this.send('DISCONNECT')
    const event = await withTimeout(this.closed)
    assert.equal(event.code, 1000)
  }
}

/** Verifies the complete response envelope and optional request correlation. */
function assertEnvelope(response, type, requestId) {
  assert.deepEqual(Object.keys(response).sort(), ['payload', 'requestId', 'type', 'version'])
  assert.equal(response.version, 1)
  assert.equal(response.type, type)
  if (requestId === null) assert.equal(response.requestId, null)
  else assert.match(response.requestId, /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i)
  assert.ok(response.payload && typeof response.payload === 'object' && !Array.isArray(response.payload))
  if (requestId !== undefined) assert.equal(response.requestId, requestId)
  return response.payload
}

/** Connects a predefined demo user through the application protocol. */
async function register(username) {
  const peer = await new Peer().open()
  const requestId = peer.send('CONNECT', { username, password })
  const payload = assertEnvelope(await peer.receive(), 'CONNECT_ACK', requestId)
  assert.match(payload.userId, /^[0-9a-f-]{36}$/i)
  assert.equal(payload.username, username)
  assert.match(payload.connectedAt, /Z$/)
  peer.userId = payload.userId
  return peer
}

before(async () => {
  if (!password) throw new Error('Set WS_TEST_PASSWORD to the demo account password before running these tests.')
  const port = await findPort()
  serverDirectory = await mkdtemp(join(tmpdir(), 'messaging-protocol-'))
  serverProcess = spawn('dotnet', [serverDll, '--urls', `http://127.0.0.1:${port}`], {
    cwd: serverDirectory,
    stdio: 'ignore',
  })
  wsUrl = `ws://127.0.0.1:${port}/ws`
  await waitForServer(`http://127.0.0.1:${port}/`)
})

after(async () => {
  for (const peer of peers) {
    if (peer.socket.readyState === WebSocket.OPEN) peer.socket.close()
  }
  if (serverProcess && serverProcess.exitCode === null) {
    serverProcess.kill()
    await new Promise(resolvePromise => serverProcess.once('exit', resolvePromise))
  }
  if (serverDirectory) await rm(serverDirectory, { recursive: true, force: true })
})

test('validates envelopes and enforces registration before ping', async () => {
  const peer = await new Peer().open()
  let requestId = peer.send('PING')
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, 'NOT_CONNECTED')

  peer.socket.send('{')
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', null).code, 'INVALID_JSON')
  requestId = peer.send('PING', [], {})
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, 'INVALID_PAYLOAD')
  requestId = peer.send('CONNECT', { username: 7 })
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, 'INVALID_PAYLOAD')
  requestId = peer.send('PING', null)
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, 'INVALID_PAYLOAD')
  requestId = peer.send('PING', {}, { version: 2 })
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, 'UNSUPPORTED_VERSION')
  requestId = peer.send('UNKNOWN')
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, 'UNKNOWN_COMMAND')
  peer.socket.send(JSON.stringify({ type: 'PING' }))
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', null).code, 'INVALID_REQUEST_ID')
  peer.socket.send(JSON.stringify({ version: 1, type: 'PING', requestId: 'invalid', payload: {} }))
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', null).code, 'INVALID_REQUEST_ID')

  peer.socket.send(new Uint8Array([1, 2]))
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', null).code, 'UNSUPPORTED_MESSAGE_TYPE')
  peer.socket.send('x'.repeat(65_537))
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', null).code, 'MESSAGE_TOO_LARGE')
  requestId = peer.send('DISCONNECT')
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, 'NOT_CONNECTED')
  peer.socket.close()
  await withTimeout(peer.closed)
})

/** Checks ping, personal delivery, sender identity, and broadcast recipients. */
async function verifyTextDelivery(vlad, alisa, bob) {
  let requestId = vlad.send('PING')
  const pong = assertEnvelope(await vlad.receive(), 'PONG', requestId)
  assert.equal(pong.userReuestId, requestId)
  assert.match(pong.serverTime, /Z$/)
  requestId = vlad.send('SEND_MESSAGE', {
    recipientId: alisa.userId, deliveryMode: 'DIRECT', contentType: 'TEXT', content: 'personal', senderId: bob.userId,
  })
  const personal = assertEnvelope(await alisa.receive(), 'NEW_MESSAGE', null)
  assert.match(personal.messageId, /^[0-9a-f-]{36}$/i)
  assert.equal(personal.senderId, vlad.userId)
  assert.equal(personal.senderUsername, 'vlad')
  assert.equal(personal.deliveryMode, 'DIRECT')
  assert.equal(personal.contentType, 'TEXT')
  assert.equal(personal.content, 'personal')
  assert.match(personal.sentAt, /Z$/)
  requestId = vlad.send('SEND_MESSAGE', { recipientId: randomUUID(), deliveryMode: 'DIRECT', contentType: 'TEXT', content: 'missing' })
  assert.equal(assertEnvelope(await vlad.receive(), 'ERROR', requestId).code, 'USER_NOT_FOUND')

  requestId = vlad.send('SEND_MESSAGE', { recipientId: null, deliveryMode: 'BROADCAST', contentType: 'TEXT', content: 'broadcast' })
  const broadcasts = []
  for (const peer of [alisa, bob]) {
    const message = assertEnvelope(await peer.receive(), 'NEW_MESSAGE', null)
    assert.equal(message.deliveryMode, 'BROADCAST')
    assert.equal(message.content, 'broadcast')
    broadcasts.push(message)
  }
  assert.deepEqual(broadcasts[0], broadcasts[1])
  await delay(100)
  assert.equal(vlad.messages.length, 0)
}

/** Checks that the existing group commands work with the common envelope. */
async function verifyGroupDelivery(vlad, alisa) {
  let requestId = vlad.send('CREATE_GROUP', { groupName: 'Protocol test group' })
  const created = assertEnvelope(await vlad.receive(), 'GROUP_CREATED', requestId)
  assert.match(created.groupId, /^[0-9a-f-]{36}$/i)
  assert.equal(created.groupName, 'Protocol test group')
  const groupId = created.groupId
  requestId = alisa.send('JOIN_GROUP', { groupId })
  const joined = assertEnvelope(await alisa.receive(), 'GROUP_JOINED', requestId)
  assert.equal(joined.groupId, groupId)
  requestId = vlad.send('SEND_GROUP_MESSAGE', { groupId, content: 'group' })
  for (const peer of [vlad, alisa]) {
    assert.deepEqual(assertEnvelope(await peer.receive(), 'GROUP_MESSAGE', null), {
      sender: 'vlad', groupId, content: 'group',
    })
  }
  requestId = alisa.send('LEAVE_GROUP', { groupId })
  const left = assertEnvelope(await alisa.receive(), 'GROUP_LEFT', requestId)
  assert.equal(left.groupId, groupId)
  requestId = alisa.send('SEND_GROUP_MESSAGE', { groupId, content: 'forbidden' })
  assert.equal(assertEnvelope(await alisa.receive(), 'ERROR', requestId).code, 'NOT_GROUP_MEMBER')
}

/** Checks that simultaneous senders cannot corrupt a recipient's WebSocket messages. */
async function verifyConcurrentDelivery(vlad, alisa, bob) {
  const contents = new Set()
  for (let index = 0; index < 20; index++) {
    for (const [peer, prefix] of [[vlad, 'v'], [bob, 'b']]) {
      const content = `${prefix}${index}`
      contents.add(content)
      peer.send('SEND_MESSAGE', { recipientId: alisa.userId, deliveryMode: 'DIRECT', contentType: 'TEXT', content })
    }
  }
  for (let index = 0; index < 40; index++) {
    const message = assertEnvelope(await alisa.receive(), 'NEW_MESSAGE', null)
    assert.ok(contents.delete(message.content))
  }
  assert.equal(contents.size, 0)
}

/** Checks duplicate registration, disconnection, and replacement of the session ID. */
async function verifyReconnect(vlad, alisa, bob) {
  const duplicate = await new Peer().open()
  let requestId = duplicate.send('CONNECT', { username: 'vlad', password })
  assert.equal(assertEnvelope(await duplicate.receive(), 'ERROR', requestId).code, 'USERNAME_TAKEN')
  duplicate.socket.close()
  await withTimeout(duplicate.closed)
  const previousUserId = vlad.userId
  await vlad.disconnect()
  const reconnected = await register('vlad')
  assert.notEqual(reconnected.userId, previousUserId)
  requestId = bob.send('SEND_MESSAGE', { recipientId: previousUserId, deliveryMode: 'DIRECT', contentType: 'TEXT', content: 'old' })
  assert.equal(assertEnvelope(await bob.receive(), 'ERROR', requestId).code, 'USER_NOT_FOUND')
  await Promise.all([reconnected.disconnect(), alisa.disconnect(), bob.disconnect()])
}

test('handles chat, groups, concurrent delivery, and the WebSocket lifecycle', async () => {
  const vlad = await register('vlad')
  const alisa = await register('alisa')
  const bob = await register('bob')
  await verifyTextDelivery(vlad, alisa, bob)
  await verifyGroupDelivery(vlad, alisa)
  await verifyConcurrentDelivery(vlad, alisa, bob)
  await verifyReconnect(vlad, alisa, bob)
})

test('invalid credentials return a correlated error and close with policy violation', async () => {
  const peer = await new Peer().open()
  const requestId = peer.send('CONNECT', { username: 'vlad', password: 'incorrect' })
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, 'INVALID_CREDENTIALS')
  assert.equal((await withTimeout(peer.closed)).code, 1008)
})

test('rejects invalid delivery modes, recipients, and unsupported content types', async () => {
  const peer = await register('max')
  const cases = [
    [{ recipientId: null, deliveryMode: 'DIRECT', contentType: 'TEXT', content: 'text' }, 'INVALID_PAYLOAD'],
    [{ recipientId: randomUUID(), deliveryMode: 'BROADCAST', contentType: 'TEXT', content: 'text' }, 'INVALID_PAYLOAD'],
    [{ recipientId: null, deliveryMode: 'OTHER', contentType: 'TEXT', content: 'text' }, 'INVALID_DELIVERY_MODE'],
    [{ recipientId: null, deliveryMode: 'BROADCAST', contentType: 'IMAGE', content: 'data' }, 'UNSUPPORTED_CONTENT_TYPE'],
    [{ recipientId: null, deliveryMode: 'BROADCAST', contentType: 'FILE', content: 'data' }, 'UNSUPPORTED_CONTENT_TYPE'],
  ]
  for (const [payload, code] of cases) {
    const requestId = peer.send('SEND_MESSAGE', payload)
    assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, code)
  }
  let requestId = peer.send('SEND_TO_ALL', { content: 'legacy' })
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, 'UNKNOWN_COMMAND')
  requestId = peer.send('CONNECT', { username: 'max', password: 'incorrect' })
  assert.equal(assertEnvelope(await peer.receive(), 'ERROR', requestId).code, 'ALREADY_CONNECTED')
  requestId = peer.send('PING')
  assert.equal(assertEnvelope(await peer.receive(), 'PONG', requestId).userReuestId, requestId)
  await peer.disconnect()
})

test('keeps command logging correlated without storing the password', async () => {
  const log = await readFile(join(serverDirectory, 'logs/user-actions.log'), 'utf8')
  const entries = log.trim().split('\n').map(line => JSON.parse(line))
  const connect = entries.find(entry => entry.action.type === 'CONNECT' && entry.action.requestedUsername === 'vlad')
  assert.ok(connect)
  assert.match(connect.action.requestId, /^[0-9a-f-]{36}$/i)
  assert.equal(Object.hasOwn(connect.action, 'password'), false)
  const unsupported = entries.filter(entry => ['FILE', 'IMAGE'].includes(entry.action.contentType))
  assert.equal(unsupported.length, 2)
  assert.ok(unsupported.every(entry => !Object.hasOwn(entry.action, 'content')))
  assert.ok(entries.some(entry => entry.action.type === 'PING'))
  assert.ok(entries.some(entry => entry.action.type === 'DISCONNECT'))
})
