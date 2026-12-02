<script setup>
import { computed, onUnmounted, ref } from 'vue'
import AuthPanel from './components/AuthPanel.vue'
import ChatPanel from './components/ChatPanel.vue'
import GroupsPanel from './components/GroupsPanel.vue'
import OnlineUsersPanel from './components/OnlineUsersPanel.vue'
import { isValidUuid } from './utils/uuid.js'

const websocketUrl = (import.meta.env.VITE_WS_URL || '').trim()
const authMode = ref('login')
const username = ref('')
const userId = ref('')
const fileAccessToken = ref('')
const password = ref('')
const groups = ref([])
const activeGroup = ref('')
const historyTarget = ref(null)
const historyOffset = ref(0)
const historyHasMore = ref(false)
const historyLoading = ref(false)
const status = ref('disconnected')
const socket = ref(null)
const isRegistered = ref(false)
const groupPanel = ref(null)
const onlineUsersPanel = ref(null)
const chatPanel = ref(null)
let connectRequestId = null
let createUserRequestId = null
let pendingPingId = null
let heartbeatInterval = null
let heartbeatTimeout = null
let disconnectTimeout = null
const pendingHistoryRequests = new Map()

const HEARTBEAT_INTERVAL_MS = 15_000
const HEARTBEAT_TIMEOUT_MS = 10_000
const DISCONNECT_TIMEOUT_MS = 5_000

const isConnected = computed(() => isRegistered.value)
const isConnecting = computed(() => ['connecting', 'authenticating', 'disconnecting'].includes(status.value))
const activeGroupName = computed(() => getGroupName(activeGroup.value))
const statusLabel = computed(() => {
  if (status.value === 'connected') return `WebSocket установлен · ${username.value.trim()}`

  return {
    disconnected: 'WebSocket отключён',
    connecting: 'Подключаемся к серверу…',
    authenticating: authMode.value === 'signup' && createUserRequestId
      ? 'WebSocket установлен · создаём учётную запись'
      : 'WebSocket установлен · проверяем вход',
    disconnecting: 'Отключаемся от сервера…',
    'auth-error': 'WebSocket установлен · ошибка входа',
    error: 'Ошибка WebSocket-соединения',
  }[status.value] || 'Состояние WebSocket неизвестно'
})

/** Adds a local status or error event to the chat component. */
function addSystemMessage(content, kind = 'system') {
  chatPanel.value?.addSystemMessage(content, kind)
}

/** Adds an incoming server message to the chat component. */
function addChatMessage(message) {
  chatPanel.value?.addChatMessage(message)
}

/** Sends a command in the shared versioned envelope and returns its identifier. */
function sendProtocolMessage(connection, type, payload = {}) {
  const requestId = createRequestId()
  connection.send(JSON.stringify({ version: 1, type, requestId, payload }))
  return requestId
}

/** Sends a protocol command through the currently open socket. */
function sendProtocolCommand(type, payload = {}) {
  const connection = socket.value
  if (connection?.readyState !== WebSocket.OPEN) throw new Error('WebSocket is not open.')
  return sendProtocolMessage(connection, type, payload)
}

/** Creates a UUID even when the page is opened outside a secure browser context. */
function createRequestId() {
  if (globalThis.crypto?.randomUUID) return globalThis.crypto.randomUUID()
  const bytes = globalThis.crypto.getRandomValues(new Uint8Array(16))
  bytes[6] = (bytes[6] & 0x0f) | 0x40
  bytes[8] = (bytes[8] & 0x3f) | 0x80
  const hex = Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('')
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`
}

/** Stops connection checks and clears the outstanding ping, if any. */
function stopHeartbeat() {
  clearInterval(heartbeatInterval)
  clearTimeout(heartbeatTimeout)
  heartbeatInterval = null
  heartbeatTimeout = null
  pendingPingId = null
}

/** Sends a ping and closes the connection if its matching pong does not arrive. */
function sendPing(connection) {
  if (socket.value !== connection || !isRegistered.value || pendingPingId) return
  try {
    pendingPingId = sendProtocolMessage(connection, 'PING')
    heartbeatTimeout = setTimeout(() => {
      if (socket.value !== connection || !pendingPingId) return
      addSystemMessage('Сервер не ответил на проверку соединения.', 'error')
      status.value = 'error'
      stopHeartbeat()
      connection.close(1000, 'Heartbeat timeout')
    }, HEARTBEAT_TIMEOUT_MS)
  } catch {
    addSystemMessage('Не удалось проверить соединение с сервером.', 'error')
    status.value = 'error'
    stopHeartbeat()
    connection.close(1000, 'Heartbeat failed')
  }
}

/** Starts periodic connection checks after registration succeeds. */
function startHeartbeat(connection) {
  stopHeartbeat()
  sendPing(connection)
  heartbeatInterval = setInterval(() => sendPing(connection), HEARTBEAT_INTERVAL_MS)
}

/** Converts a server notification into the chat component's message model. */
function handleChatResponse(type, payload) {
  const outgoing = payload.sender?.username === username.value.trim()
  addChatMessage({
    kind: outgoing ? 'outgoing' : 'incoming',
    messageId: payload.messageId,
    sender: payload.sender?.username || 'Неизвестный пользователь',
    recipient: payload.recipient?.username,
    groupId: type === 'GROUP_MESSAGE' ? payload.groupId : undefined,
    groupName: type === 'GROUP_MESSAGE' ? getGroupName(payload.groupId) : undefined,
    isBroadcast: payload.deliveryMode === 'BROADCAST',
    content: payload.content || '',
    sentAt: payload.sentAt,
  })
}

/** Shows the file notification delivered over the authenticated WebSocket. */
function handleFileAvailable(payload) {
  const fileId = typeof payload.fileId === 'string' ? payload.fileId : ''
  if (!fileId) {
    addSystemMessage('Получено уведомление о файле без корректного ID.', 'error')
    return
  }

  const sender = payload.sender?.username || 'Неизвестный пользователь'
  addChatMessage({
    kind: sender === username.value.trim() ? 'outgoing' : 'incoming',
    messageId: payload.messageId || fileId,
    fileId,
    fileName: payload.fileName || 'вложение',
    sizeBytes: Number(payload.sizeBytes) || 0,
    contentType: payload.contentType || 'application/octet-stream',
    sender,
    groupId: payload.deliveryMode === 'GROUP' ? payload.groupId : undefined,
    groupName: payload.deliveryMode === 'GROUP' ? getGroupName(payload.groupId) : undefined,
    isBroadcast: payload.deliveryMode === 'BROADCAST',
    content: typeof payload.caption === 'string' ? payload.caption : '',
    sentAt: payload.sentAt,
  })
}

/** Returns the known display name for a group identifier. */
function getGroupName(groupId) {
  return groups.value.find(group => group.groupId === groupId)?.groupName || 'группе'
}

/** Applies a correlated history response and records its next older-page offset. */
function handleHistoryResponse(requestId, payload) {
  const pending = pendingHistoryRequests.get(requestId)
  if (!pending) return

  pendingHistoryRequests.delete(requestId)
  historyLoading.value = pendingHistoryRequests.size > 0
  historyTarget.value = pending.target
  const pageLength = Array.isArray(payload.messages) ? payload.messages.length : 0
  historyOffset.value = pending.offset + pageLength
  historyHasMore.value = payload.hasMore === true
  chatPanel.value?.addHistoryPage(pending.target, payload)
}

/** Displays a server error and clears the matching pending operation. */
function handleProtocolError(connection, payload, requestId) {
  const message = payload.message || 'Сервер сообщил об ошибке.'
  addSystemMessage(message, 'error')
  if (requestId && pendingHistoryRequests.delete(requestId)) {
    historyLoading.value = pendingHistoryRequests.size > 0
  }
  groupPanel.value?.handleProtocolError(requestId, message)
  onlineUsersPanel.value?.handleProtocolError(requestId, message)

  if (!isRegistered.value && status.value === 'authenticating') {
    socket.value = null
    status.value = 'auth-error'
    connection.close(1000, 'Registration failed')
  }
}

/** Parses a server envelope and routes its payload to the owning component. */
function handleServerMessage(connection, event) {
  if (socket.value !== connection) return
  let response
  try {
    response = JSON.parse(event.data)
  } catch {
    addSystemMessage('Сервер прислал сообщение в неизвестном формате.', 'error')
    return
  }

  if (!response || response.version !== 1 || typeof response.type !== 'string'
    || (response.requestId !== null && typeof response.requestId !== 'string') || !response.payload
    || typeof response.payload !== 'object' || Array.isArray(response.payload)) {
    addSystemMessage('Сервер прислал сообщение в неизвестном формате.', 'error')
    return
  }

  const { type, requestId, payload } = response
  if (type === 'CONNECT_ACK' && requestId === connectRequestId && status.value === 'authenticating') {
    handleConnectAcknowledgement(connection, payload)
  } else if (type === 'PONG') {
    handlePong(requestId, payload)
  } else if (type === 'NEW_MESSAGE' || type === 'GROUP_MESSAGE') {
    handleChatResponse(type, payload)
  } else if (type === 'MESSAGE_SENT') {
    chatPanel.value?.handleMessageSent(requestId, payload)
  } else if (type === 'FILE_AVAILABLE') {
    handleFileAvailable(payload)
  } else if (type === 'USER_CREATED' && requestId === createUserRequestId && status.value === 'authenticating') {
    createUserRequestId = null
    sendConnectRequest(connection, username.value.trim(), password.value)
  } else if (type === 'MESSAGE_HISTORY') {
    handleHistoryResponse(requestId, payload)
  } else if (type === 'ONLINE_USERS_FOUND') {
    onlineUsersPanel.value?.handleProtocolMessage(type, payload, requestId)
  } else if (['GROUP_CREATED', 'GROUP_JOINED', 'GROUP_LEFT', 'GROUPS_FOUND'].includes(type)) {
    groupPanel.value?.handleProtocolMessage(type, payload, requestId)
  } else if (type === 'ERROR') {
    handleProtocolError(connection, payload, requestId)
  } else {
    addSystemMessage('Получен неизвестный ответ сервера.', 'error')
  }
}

/** Validates the assigned user identifier and completes the authenticated state. */
function handleConnectAcknowledgement(connection, payload) {
  if (!isValidUuid(payload.userId) || typeof payload.fileAccessToken !== 'string' || payload.fileAccessToken.length !== 64) {
    addSystemMessage('Сервер не прислал корректные данные активной сессии.', 'error')
    status.value = 'error'
    connection.close(1000, 'Invalid registration response')
    return
  }
  userId.value = payload.userId
  fileAccessToken.value = payload.fileAccessToken
  isRegistered.value = true
  status.value = 'connected'
  password.value = ''
  addSystemMessage(`Вы подключились как ${username.value.trim()}.`)
  startHeartbeat(connection)
}

/** Clears a matching ping timeout when the server confirms the heartbeat. */
function handlePong(requestId, payload) {
  if (requestId !== pendingPingId || payload.userReuestId !== pendingPingId) return
  clearTimeout(heartbeatTimeout)
  heartbeatTimeout = null
  pendingPingId = null
}

/** Sends CONNECT after the socket opens or user creation succeeds. */
function sendConnectRequest(connection, cleanUsername, cleanPassword) {
  try {
    connectRequestId = sendProtocolMessage(connection, 'CONNECT', {
      username: cleanUsername,
      password: cleanPassword,
    })
  } catch {
    status.value = 'error'
    addSystemMessage('Не удалось отправить запрос на подключение.', 'error')
    connection.close(1000, 'Registration failed')
  }
}

/** Starts login or registration after the WebSocket handshake succeeds. */
function handleConnectionOpen(connection, cleanUsername, cleanPassword, mode) {
  if (socket.value !== connection) {
    connection.close(1000, 'Connection cancelled')
    return
  }
  status.value = 'authenticating'
  try {
    if (mode === 'signup') {
      createUserRequestId = sendProtocolMessage(connection, 'CREATE_USER', {
        username: cleanUsername,
        password: cleanPassword,
      })
    } else {
      sendConnectRequest(connection, cleanUsername, cleanPassword)
    }
  } catch {
    status.value = 'error'
    addSystemMessage('Не удалось отправить запрос на подключение.', 'error')
    connection.close(1000, 'Registration failed')
  }
}

/** Clears connection state and component-owned session data after close. */
function handleConnectionClose(connection) {
  if (socket.value !== connection) return
  const wasRegistered = isRegistered.value
  stopHeartbeat()
  clearTimeout(disconnectTimeout)
  disconnectTimeout = null
  connectRequestId = null
  createUserRequestId = null
  pendingHistoryRequests.clear()
  historyLoading.value = false
  socket.value = null
  isRegistered.value = false
  userId.value = ''
  fileAccessToken.value = ''
  if (status.value !== 'error') status.value = 'disconnected'
  if (!wasRegistered) return

  resetSession()
  addSystemMessage('Соединение с сервером закрыто.')
}

/** Resets group and history state shared by the root component. */
function resetSession() {
  groups.value = []
  activeGroup.value = ''
  groupPanel.value?.resetSession()
  onlineUsersPanel.value?.resetSession()
  historyTarget.value = null
  historyOffset.value = 0
  historyHasMore.value = false
}

/** Fills the direct-message recipient with the selected online user's ID. */
function selectOnlineUser(userId) {
  chatPanel.value?.setRecipientId(userId)
}

/** Attaches the protocol and lifecycle event handlers to a WebSocket. */
function attachConnectionHandlers(connection, cleanUsername, cleanPassword, mode) {
  connection.addEventListener('open', () => handleConnectionOpen(connection, cleanUsername, cleanPassword, mode))
  connection.addEventListener('message', event => handleServerMessage(connection, event))
  connection.addEventListener('error', () => {
    if (socket.value !== connection) return
    status.value = 'error'
    addSystemMessage('Не удалось подключиться. Проверьте адрес и запущен ли сервер.', 'error')
  })
  connection.addEventListener('close', () => handleConnectionClose(connection))
}

/** Opens a WebSocket and starts the selected login or registration flow. */
function connect(credentials) {
  const cleanUsername = String(credentials?.username ?? username.value).trim()
  const cleanPassword = String(credentials?.password ?? password.value)
  const mode = credentials?.mode ?? authMode.value
  username.value = cleanUsername
  password.value = cleanPassword
  authMode.value = mode

  if (!cleanUsername || !cleanPassword) {
    addSystemMessage('Укажите имя пользователя и пароль.', 'error')
    return
  }
  if (!websocketUrl) {
    addSystemMessage('В конфигурации фронтенда не задан VITE_WS_URL.', 'error')
    return
  }
  if ([WebSocket.OPEN, WebSocket.CONNECTING].includes(socket.value?.readyState)) return

  status.value = 'connecting'
  isRegistered.value = false
  try {
    const connection = new WebSocket(websocketUrl)
    socket.value = connection
    attachConnectionHandlers(connection, cleanUsername, cleanPassword, mode)
  } catch {
    socket.value = null
    status.value = 'error'
    addSystemMessage('Не удалось открыть WebSocket. Проверьте адрес.', 'error')
  }
}

/** Switches between sign-in and account creation before connecting. */
function setAuthMode(mode) {
  if (isConnecting.value || isConnected.value) return
  authMode.value = mode
  status.value = 'disconnected'
}

/** Requests a graceful disconnect and clears session-owned group state. */
function disconnect() {
  const connection = socket.value
  if (!connection) return
  stopHeartbeat()
  isRegistered.value = false
  userId.value = ''
  fileAccessToken.value = ''
  status.value = 'disconnecting'
  resetSession()
  addSystemMessage('Вы отключились от чата.')

  if (connection.readyState !== WebSocket.OPEN) return
  try {
    sendProtocolMessage(connection, 'DISCONNECT')
    disconnectTimeout = setTimeout(() => connection.close(1000, 'Disconnect timeout'), DISCONNECT_TIMEOUT_MS)
  } catch {
    connection.close(1000, 'Disconnect failed')
  }
}

/** Sends a correlated history request and tracks its response pagination. */
function requestHistory(target, offset) {
  if (!isRegistered.value || socket.value?.readyState !== WebSocket.OPEN) {
    addSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }
  if (historyLoading.value) return

  const payload = {
    conversationType: target.conversationType,
    peerUsername: target.peerUsername,
    groupId: target.groupId,
    offset,
    limit: 50,
  }
  try {
    const requestId = sendProtocolCommand('GET_HISTORY', payload)
    pendingHistoryRequests.set(requestId, { target, offset })
    historyLoading.value = true
  } catch {
    addSystemMessage('Не удалось запросить историю сообщений.', 'error')
  }
}

/** Loads the latest page of a direct conversation by the peer's username. */
function loadDirectHistory(peerUsername) {
  const cleanPeerUsername = String(peerUsername || '').trim()
  if (!cleanPeerUsername) {
    addSystemMessage('Укажите имя собеседника для загрузки истории.', 'error')
    return
  }
  const target = { conversationType: 'DIRECT', peerUsername: cleanPeerUsername }
  beginHistory(target)
}

/** Loads the latest page of the selected group's conversation history. */
function loadGroupHistory() {
  if (!isValidUuid(activeGroup.value)) {
    addSystemMessage('Сначала выберите группу.', 'error')
    return
  }
  beginHistory({ conversationType: 'GROUP', groupId: activeGroup.value })
}

/** Resets visible history pagination and requests its latest page. */
function beginHistory(target) {
  chatPanel.value?.clearHistory()
  historyTarget.value = target
  historyOffset.value = 0
  historyHasMore.value = false
  requestHistory(target, 0)
}

/** Requests the next page of older messages for the current history target. */
function loadOlderHistory() {
  if (!historyTarget.value || !historyHasMore.value || historyLoading.value) return
  requestHistory(historyTarget.value, historyOffset.value)
}

onUnmounted(() => {
  const connection = socket.value
  stopHeartbeat()
  if (connection?.readyState === WebSocket.OPEN) disconnect()
  if (connection?.readyState === WebSocket.CONNECTING) {
    connection.addEventListener('open', () => connection.close(), { once: true })
  }
})
</script>

<template>
  <div class="page-shell">
    <main id="top" class="workspace">
      <div class="workspace-sidebar">
        <AuthPanel
          v-model:username="username"
          v-model:password="password"
          :auth-mode="authMode"
          :status="status"
          :is-connected="isConnected"
          :is-connecting="isConnecting"
          :user-id="userId"
          @submit="connect"
          @disconnect="disconnect"
          @change-auth-mode="setAuthMode"
        />
        <OnlineUsersPanel
          ref="onlineUsersPanel"
          :is-connected="isConnected"
          :send-command="sendProtocolCommand"
          @select-user="selectOnlineUser"
        />
        <GroupsPanel
          ref="groupPanel"
          v-model:groups="groups"
          v-model:active-group="activeGroup"
          :is-connected="isConnected"
          :history-loading="historyLoading"
          :history-has-more="historyHasMore"
          :send-command="sendProtocolCommand"
          @load-direct-history="loadDirectHistory"
          @load-group-history="loadGroupHistory"
          @load-older-history="loadOlderHistory"
          @system-message="addSystemMessage"
        />
      </div>
      <ChatPanel
        ref="chatPanel"
        :is-connected="isConnected"
        :username="username"
        :active-group="activeGroup"
        :active-group-name="activeGroupName"
        :file-access-token="fileAccessToken"
        :send-command="sendProtocolCommand"
        :get-group-name="getGroupName"
      />
    </main>
  </div>
</template>
