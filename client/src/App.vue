<script setup>
import { computed, nextTick, onUnmounted, reactive, ref } from 'vue'

const websocketUrl = (import.meta.env.VITE_WS_URL || '').trim()
const authMode = ref('login')
const username = ref('')
const userId = ref('')
const password = ref('')
const recipient = ref('')
const groupNameInput = ref('')
const isPrivateGroup = ref(false)
const createGroupPassword = ref('')
const joinGroupPassword = ref('')
const groupSearchName = ref('')
const groupSearchOffset = ref(0)
const groupSearchResults = ref([])
const isGroupWindowOpen = ref(false)
const selectedJoinGroup = ref(null)
const groups = ref([])
const activeGroup = ref('')
const historyPeerUsername = ref('')
const historyTarget = ref(null)
const historyOffset = ref(0)
const historyHasMore = ref(false)
const historyLoading = ref(false)
const draft = ref('')
const status = ref('disconnected')
const socket = ref(null)
const isRegistered = ref(false)
const messages = ref([])
const messageList = ref(null)
let nextMessageId = 0
let connectRequestId = null
let createUserRequestId = null
let pendingPingId = null
let heartbeatInterval = null
let heartbeatTimeout = null
let disconnectTimeout = null
const pendingHistoryRequests = new Map()
const pendingGroupJoinRequests = reactive(new Map())
const groupWindowError = ref('')

const HEARTBEAT_INTERVAL_MS = 15_000
const HEARTBEAT_TIMEOUT_MS = 10_000
const DISCONNECT_TIMEOUT_MS = 5_000

const isConnected = computed(() => isRegistered.value)
const isConnecting = computed(() => ['connecting', 'authenticating', 'disconnecting'].includes(status.value))
const statusLabel = computed(() => {
  if (status.value === 'connected') {
    return `WebSocket установлен · ${username.value.trim()}`
  }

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

const recipientInitial = computed(() => recipient.value.trim().charAt(0).toUpperCase() || '…')

/** Adds a local status or error event to the conversation. */
function addSystemMessage(content, kind = 'system') {
  messages.value.push({
    id: nextMessageId++,
    kind,
    content,
    time: new Date(),
  })
  scrollToLatest()
}

/** Adds an incoming or outgoing text message to the conversation. */
function addChatMessage(message) {
  if (message.messageId && messages.value.some(existing => existing.messageId === message.messageId)) return

  messages.value.push({
    id: message.messageId || nextMessageId++,
    messageId: message.messageId || null,
    kind: message.kind,
    sender: message.sender,
    recipient: message.recipient,
    groupId: message.groupId,
    groupName: message.groupName,
    isBroadcast: message.isBroadcast,
    content: message.content,
    time: message.sentAt ? new Date(message.sentAt) : new Date(),
    isHistory: Boolean(message.isHistory),
  })
  scrollToLatest()
}

/** Scrolls the conversation to its latest message after Vue updates the DOM. */
async function scrollToLatest() {
  await nextTick()
  if (messageList.value) {
    messageList.value.scrollTop = messageList.value.scrollHeight
  }
}

/** Sends a command in the common versioned envelope and returns its identifier. */
function sendProtocolMessage(connection, type, payload = {}) {
  const requestId = createRequestId()
  connection.send(JSON.stringify({ version: 1, type, requestId, payload }))
  return requestId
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

/** Starts periodic checks after the server confirms registration. */
function startHeartbeat(connection) {
  stopHeartbeat()
  sendPing(connection)
  heartbeatInterval = setInterval(() => sendPing(connection), HEARTBEAT_INTERVAL_MS)
}

/** Adds a delivered personal, broadcast, or group message to the conversation. */
function handleChatResponse(type, payload) {
  if (type === 'NEW_MESSAGE') {
    addChatMessage({
      kind: payload.sender?.username === username.value.trim() ? 'outgoing' : 'incoming',
      messageId: payload.messageId,
      sender: payload.sender?.username || 'Неизвестный пользователь',
      isBroadcast: payload.deliveryMode === 'BROADCAST',
      content: payload.content || '',
      sentAt: payload.sentAt,
    })
    return
  }

  addChatMessage({
    kind: payload.sender?.username === username.value.trim() ? 'outgoing' : 'incoming',
    messageId: payload.messageId,
    sender: payload.sender?.username || 'Неизвестный пользователь',
    groupId: payload.groupId,
    groupName: getGroupName(payload.groupId),
    content: payload.content || '',
    sentAt: payload.sentAt,
  })
}

/** Adds a chronological history page before the messages already on screen. */
async function addHistoryPage(target, payload) {
  const records = Array.isArray(payload.messages) ? payload.messages : []
  const knownIds = new Set(messages.value.map(message => message.messageId).filter(Boolean))
  const page = records
    .filter(message => !message.messageId || !knownIds.has(message.messageId))
    .map(message => ({
      id: message.messageId || nextMessageId++,
      messageId: message.messageId || null,
      kind: message.sender?.username === username.value.trim() ? 'outgoing' : 'incoming',
      sender: message.sender?.username || 'Неизвестный пользователь',
      recipient: target.peerUsername,
      groupId: message.groupId,
      groupName: getGroupName(message.groupId),
      isBroadcast: false,
      content: message.content || '',
      time: new Date(message.sentAt),
      isHistory: true,
    }))
  const previousHeight = messageList.value?.scrollHeight || 0
  messages.value = [...page, ...messages.value]
  await nextTick()
  if (previousHeight && messageList.value) {
    messageList.value.scrollTop += messageList.value.scrollHeight - previousHeight
  } else {
    scrollToLatest()
  }
}

/** Applies a group membership confirmation from the server. */
function handleGroupResponse(type, payload, requestId) {
  if (type === 'GROUP_CREATED' || type === 'GROUP_JOINED') {
    const joinedGroupId = payload.groupId
    if (requestId) pendingGroupJoinRequests.delete(requestId)
    if (isValidUuid(joinedGroupId)) {
      const knownGroup = findGroupSummary(joinedGroupId)
      const group = {
        groupId: joinedGroupId,
        groupName: payload.groupName || knownGroup?.groupName || 'Без названия',
        isPrivate: typeof payload.isPrivate === 'boolean' ? payload.isPrivate : knownGroup?.isPrivate === true,
      }
      rememberGroup(group)
      activeGroup.value = joinedGroupId
      addSystemMessage(
        type === 'GROUP_CREATED'
          ? `Группа «${group.groupName}» создана.`
          : `Вы вступили в группу «${group.groupName}».`,
      )
      if (type === 'GROUP_JOINED') {
        groupWindowError.value = ''
        closeGroupWindow()
      }
    }
    return
  }

  if (type === 'GROUP_LEFT') {
    const leftGroupId = payload.groupId
    const leftGroupName = getGroupName(leftGroupId)
    groups.value = groups.value.filter(group => group.groupId !== leftGroupId)
    if (activeGroup.value === leftGroupId) activeGroup.value = groups.value[0]?.groupId || ''
    addSystemMessage(`Вы вышли из группы «${leftGroupName}».`)
    return
  }
}

/** Opens the group picker with valid summaries returned by FIND_GROUPS. */
function handleGroupsFound(payload) {
  const results = Array.isArray(payload.groups) ? payload.groups : []
  groupSearchResults.value = results.filter(group =>
    group && isValidUuid(group.groupId) && typeof group.groupName === 'string' && typeof group.isPrivate === 'boolean',
  )
  isGroupWindowOpen.value = true
  selectedJoinGroup.value = null
  joinGroupPassword.value = ''
}

/** Finds known display details for a group without exposing its identifier. */
function findGroupSummary(groupId) {
  return groups.value.find(group => group.groupId === groupId)
    || groupSearchResults.value.find(group => group.groupId === groupId)
}

/** Returns a group name for chat labels, falling back to a neutral word. */
function getGroupName(groupId) {
  return findGroupSummary(groupId)?.groupName || 'группе'
}

/** Stores a joined group summary and updates it if the group is already known. */
function rememberGroup(group) {
  const index = groups.value.findIndex(existing => existing.groupId === group.groupId)
  if (index === -1) groups.value.push(group)
  else groups.value[index] = group
}

/** Prevents duplicate join requests while a group response is pending. */
function isGroupJoinPending(groupId) {
  return [...pendingGroupJoinRequests.values()].includes(groupId)
}

/** Applies a correlated history response and records the next older-page offset. */
function handleHistoryResponse(requestId, payload) {
  const pending = pendingHistoryRequests.get(requestId)
  if (!pending) return

  pendingHistoryRequests.delete(requestId)
  historyLoading.value = pendingHistoryRequests.size > 0
  historyTarget.value = pending.target
  const pageLength = Array.isArray(payload.messages) ? payload.messages.length : 0
  historyOffset.value = pending.offset + pageLength
  historyHasMore.value = payload.hasMore === true
  addHistoryPage(pending.target, payload)
}

/** Displays a protocol error and ends a rejected registration. */
function handleProtocolError(connection, payload, requestId) {
  addSystemMessage(payload.message || 'Сервер сообщил об ошибке.', 'error')
  if (requestId && pendingHistoryRequests.has(requestId)) {
    pendingHistoryRequests.delete(requestId)
    historyLoading.value = false
  }
  if (requestId && pendingGroupJoinRequests.has(requestId)) {
    pendingGroupJoinRequests.delete(requestId)
    joinGroupPassword.value = ''
    if (isGroupWindowOpen.value) groupWindowError.value = payload.message || 'Не удалось вступить в группу.'
  }
  if (!isRegistered.value && status.value === 'authenticating') {
    socket.value = null
    status.value = 'auth-error'
    connection.close(1000, 'Registration failed')
  }
}

/** Parses a server envelope and routes its payload to the appropriate handler. */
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
    if (!isValidUuid(payload.userId)) {
      addSystemMessage('Сервер не прислал корректный ID пользователя.', 'error')
      status.value = 'error'
      connection.close(1000, 'Invalid registration response')
      return
    }
    userId.value = payload.userId
    isRegistered.value = true
    status.value = 'connected'
    password.value = ''
    addSystemMessage(`Вы подключились как ${username.value.trim()}.`)
    startHeartbeat(connection)
  } else if (type === 'PONG') {
    if (requestId === pendingPingId && payload.userReuestId === pendingPingId) {
      clearTimeout(heartbeatTimeout)
      heartbeatTimeout = null
      pendingPingId = null
    }
  } else if (type === 'NEW_MESSAGE' || type === 'GROUP_MESSAGE') {
    handleChatResponse(type, payload)
  } else if (type === 'USER_CREATED' && requestId === createUserRequestId && status.value === 'authenticating') {
    createUserRequestId = null
    sendConnectRequest(connection, username.value.trim(), password.value)
  } else if (type === 'MESSAGE_HISTORY') {
    handleHistoryResponse(requestId, payload)
  } else if (['GROUP_CREATED', 'GROUP_JOINED', 'GROUP_LEFT'].includes(type)) {
    handleGroupResponse(type, payload, requestId)
  } else if (type === 'GROUPS_FOUND') {
    handleGroupsFound(payload)
  } else if (type === 'ERROR') {
    handleProtocolError(connection, payload, requestId)
  } else {
    addSystemMessage('Получен неизвестный ответ сервера.', 'error')
  }
}

/** Registers the selected user after the WebSocket handshake succeeds. */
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

/** Clears connection state and timers after the WebSocket closes. */
function handleConnectionClose(connection) {
  if (socket.value !== connection) return

  const wasRegistered = isRegistered.value
  stopHeartbeat()
  clearTimeout(disconnectTimeout)
  disconnectTimeout = null
  connectRequestId = null
  createUserRequestId = null
  pendingHistoryRequests.clear()
  pendingGroupJoinRequests.clear()
  historyLoading.value = false
  socket.value = null
  isRegistered.value = false
  userId.value = ''
  if (status.value !== 'error') status.value = 'disconnected'
  if (wasRegistered) {
    groups.value = []
    groupSearchResults.value = []
    pendingGroupJoinRequests.clear()
    closeGroupWindow()
    activeGroup.value = ''
    addSystemMessage('Соединение с сервером закрыто.')
  }
}

/** Attaches the protocol and lifecycle event handlers to a WebSocket. */
function attachConnectionHandlers(connection, cleanUsername, cleanPassword, mode) {
  connection.addEventListener('open', () => handleConnectionOpen(connection, cleanUsername, cleanPassword, mode))
  connection.addEventListener('message', event => handleServerMessage(connection, event))
  connection.addEventListener('error', () => {
    if (socket.value === connection) {
      status.value = 'error'
      addSystemMessage('Не удалось подключиться. Проверьте адрес и запущен ли сервер.', 'error')
    }
  })
  connection.addEventListener('close', () => handleConnectionClose(connection))
}

/** Opens a WebSocket and registers the chosen username with the server. */
function connect() {
  const cleanUsername = username.value.trim()
  const cleanPassword = password.value
  const mode = authMode.value

  if (!cleanUsername || !cleanPassword) {
    addSystemMessage('Укажите имя пользователя и пароль.', 'error')
    return
  }

  if (!websocketUrl) {
    addSystemMessage('В конфигурации фронтенда не задан VITE_WS_URL.', 'error')
    return
  }

  if (socket.value?.readyState === WebSocket.OPEN || socket.value?.readyState === WebSocket.CONNECTING) return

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

/** Switches between sign-in and account creation forms before connecting. */
function setAuthMode(mode) {
  if (isConnecting.value || isConnected.value) return
  authMode.value = mode
  status.value = 'disconnected'
}

/** Requests a graceful disconnect and waits for the server's close frame. */
function disconnect() {
  const connection = socket.value
  if (!connection) return

  stopHeartbeat()
  isRegistered.value = false
  userId.value = ''
  status.value = 'disconnecting'
  groups.value = []
  groupSearchResults.value = []
  pendingGroupJoinRequests.clear()
  closeGroupWindow()
  activeGroup.value = ''
  historyTarget.value = null
  historyOffset.value = 0
  historyHasMore.value = false
  addSystemMessage('Вы отключились от чата.')

  if (connection.readyState === WebSocket.OPEN) {
    try {
      sendProtocolMessage(connection, 'DISCONNECT')
      disconnectTimeout = setTimeout(() => connection.close(1000, 'Disconnect timeout'), DISCONNECT_TIMEOUT_MS)
    } catch {
      connection.close(1000, 'Disconnect failed')
    }
  }
}

/** Sends a text message to the recipient entered in the form. */
function sendMessage() {
  const connection = socket.value
  const cleanRecipient = recipient.value.trim()
  const content = draft.value.trim()

  if (!isRegistered.value || connection?.readyState !== WebSocket.OPEN) {
    addSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }

  if (!cleanRecipient || !content) return
  if (!isValidUuid(cleanRecipient)) {
    addSystemMessage('Укажите корректный ID получателя.', 'error')
    return
  }

  try {
    sendProtocolMessage(connection, 'SEND_MESSAGE', {
      recipientId: cleanRecipient,
      deliveryMode: 'DIRECT',
      contentType: 'TEXT',
      content,
    })
    addChatMessage({
      kind: 'outgoing',
      sender: username.value.trim(),
      recipient: cleanRecipient,
      content,
    })
    draft.value = ''
  } catch {
    addSystemMessage('Сообщение не удалось отправить.', 'error')
  }
}

/** Sends the draft message to every user currently connected to the server. */
function sendToAll() {
  const connection = socket.value
  const content = draft.value.trim()

  if (!isRegistered.value || connection?.readyState !== WebSocket.OPEN) {
    addSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }

  if (!content) return

  try {
    sendProtocolMessage(connection, 'SEND_MESSAGE', {
      recipientId: null,
      deliveryMode: 'BROADCAST',
      contentType: 'TEXT',
      content,
    })
    addChatMessage({
      kind: 'outgoing',
      sender: username.value.trim(),
      isBroadcast: true,
      content,
    })
    draft.value = ''
  } catch {
    addSystemMessage('Сообщение не удалось отправить всем.', 'error')
  }
}

/** Checks the UUID format used for active user identifiers. */
function isValidUuid(value) {
  return typeof value === 'string'
    && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)
    && value !== '00000000-0000-0000-0000-000000000000'
}

/** Creates a group by name and lets the server generate its identifier. */
function createGroup() {
  const connection = socket.value
  const groupName = groupNameInput.value.trim()

  if (!isRegistered.value || connection?.readyState !== WebSocket.OPEN) {
    addSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }

  if (!groupName) {
    addSystemMessage('Укажите имя группы.', 'error')
    return
  }

  if (isPrivateGroup.value && !createGroupPassword.value) {
    addSystemMessage('Для приватной группы укажите пароль.', 'error')
    return
  }

  try {
    sendProtocolMessage(connection, 'CREATE_GROUP', {
      groupName,
      isPrivate: isPrivateGroup.value,
      password: isPrivateGroup.value ? createGroupPassword.value : null,
    })
    groupNameInput.value = ''
    createGroupPassword.value = ''
    isPrivateGroup.value = false
  } catch {
    addSystemMessage('Группу не удалось создать.', 'error')
  }
}

/** Opens the password prompt for private groups or joins public groups immediately. */
function selectGroupToJoin(group) {
  groupWindowError.value = ''
  selectedJoinGroup.value = group.isPrivate ? group : null
  joinGroupPassword.value = ''
  if (!group.isPrivate) sendGroupJoin(group, null)
}

/** Sends JOIN_GROUP with the selected group's password when it is private. */
function joinSelectedGroup() {
  const group = selectedJoinGroup.value
  if (!group) return
  if (!joinGroupPassword.value) {
    groupWindowError.value = 'Для приватной группы укажите пароль.'
    return
  }
  sendGroupJoin(group, joinGroupPassword.value)
}

/** Cancels the selected private-group join without closing the group list. */
function cancelGroupSelection() {
  selectedJoinGroup.value = null
  joinGroupPassword.value = ''
  groupWindowError.value = ''
}

/** Sends JOIN_GROUP for a known group without showing its ID in the interface. */
function sendGroupJoin(group, groupPassword) {
  const connection = socket.value

  if (!isRegistered.value || connection?.readyState !== WebSocket.OPEN) {
    addSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }

  try {
    groupWindowError.value = ''
    const requestId = sendProtocolMessage(connection, 'JOIN_GROUP', {
      groupId: group.groupId,
      password: group.isPrivate ? groupPassword : null,
    })
    pendingGroupJoinRequests.set(requestId, group.groupId)
  } catch {
    groupWindowError.value = 'Не удалось отправить запрос на вступление.'
  }
}

/** Leaves the currently selected group. */
function leaveActiveGroup() {
  const connection = socket.value
  if (!activeGroup.value || !isRegistered.value || connection?.readyState !== WebSocket.OPEN) return

  try {
    sendProtocolMessage(connection, 'LEAVE_GROUP', { groupId: activeGroup.value })
  } catch {
    addSystemMessage('Не удалось выйти из группы.', 'error')
  }
}

/** Closes the group picker and clears any private-group password from the form. */
function closeGroupWindow() {
  isGroupWindowOpen.value = false
  selectedJoinGroup.value = null
  joinGroupPassword.value = ''
  groupWindowError.value = ''
}

/** Sends the optional name filter and required integer offset to FIND_GROUPS. */
function findGroups() {
  const connection = socket.value
  const rawOffset = groupSearchOffset.value
  const offset = Number(rawOffset)

  if (!isRegistered.value || connection?.readyState !== WebSocket.OPEN) {
    addSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }

  if (String(rawOffset).trim() === '' || !Number.isInteger(offset) || offset < 0 || offset > 2_147_483_647) {
    addSystemMessage('Смещение должно быть целым неотрицательным числом.', 'error')
    return
  }

  try {
    closeGroupWindow()
    sendProtocolMessage(connection, 'FIND_GROUPS', {
      name: groupSearchName.value.trim(),
      offset,
    })
  } catch {
    addSystemMessage('Не удалось отправить запрос на поиск групп.', 'error')
  }
}

/** Sends a history request and tracks its correlated response. */
function requestHistory(target, offset) {
  const connection = socket.value
  if (!isRegistered.value || connection?.readyState !== WebSocket.OPEN) {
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
    const requestId = sendProtocolMessage(connection, 'GET_HISTORY', payload)
    pendingHistoryRequests.set(requestId, { target, offset })
    historyLoading.value = true
  } catch {
    addSystemMessage('Не удалось запросить историю сообщений.', 'error')
  }
}

/** Loads the latest page of a direct conversation by the other account's username. */
function loadDirectHistory() {
  const peerUsername = historyPeerUsername.value.trim()
  if (!peerUsername) {
    addSystemMessage('Укажите имя собеседника для загрузки истории.', 'error')
    return
  }

  const target = { conversationType: 'DIRECT', peerUsername }
  messages.value = messages.value.filter(message => !message.isHistory)
  historyTarget.value = target
  historyOffset.value = 0
  historyHasMore.value = false
  requestHistory(target, 0)
}

/** Loads the latest page of the selected group's history. */
function loadGroupHistory() {
  if (!isValidUuid(activeGroup.value)) {
    addSystemMessage('Сначала выберите группу.', 'error')
    return
  }

  const target = { conversationType: 'GROUP', groupId: activeGroup.value }
  messages.value = messages.value.filter(message => !message.isHistory)
  historyTarget.value = target
  historyOffset.value = 0
  historyHasMore.value = false
  requestHistory(target, 0)
}

/** Requests the next page of older messages for the currently selected history target. */
function loadOlderHistory() {
  if (!historyTarget.value || !historyHasMore.value || historyLoading.value) return
  requestHistory(historyTarget.value, historyOffset.value)
}

/** Sends the draft message to the selected group. */
function sendGroupMessage() {
  const connection = socket.value
  const content = draft.value.trim()

  if (!isRegistered.value || connection?.readyState !== WebSocket.OPEN) {
    addSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }

  if (!activeGroup.value || !content) return

  try {
    sendProtocolMessage(connection, 'SEND_GROUP_MESSAGE', {
      groupId: activeGroup.value,
      content,
    })
    draft.value = ''
  } catch {
    addSystemMessage('Сообщение группе не удалось отправить.', 'error')
  }
}

/** Formats a message timestamp for display. */
function formatTime(date) {
  return new Intl.DateTimeFormat('ru-RU', {
    hour: '2-digit',
    minute: '2-digit',
  }).format(date)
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
    <header class="topbar">
      <a class="brand" href="#top" aria-label="К началу страницы">
        <span class="brand-mark" aria-hidden="true">M</span>
        <span class="brand-name">Messenger</span>
      </a>
      <span class="topbar-caption">ЧАТ ПО WEBSOCKET</span>
      <details class="group-window">
        <summary aria-label="Открыть или закрыть окно управления группами">
          <span class="group-window-icon" aria-hidden="true">▦</span>
          <span class="group-window-label">Группы</span>
        </summary>
        <section class="group-tools" aria-label="Управление группами и история">
          <header class="group-window-heading">
            <div>
              <div class="card-eyebrow">ПРОСТРАНСТВО ОБЩЕНИЯ</div>
              <h2>Группы и история</h2>
            </div>
            <p>Создавайте группы, находите сообщества и возвращайтесь к перепискам.</p>
          </header>
          <div class="group-tools-heading">УПРАВЛЕНИЕ ГРУППАМИ</div>
          <label for="group-name">Имя новой группы</label>
          <input
            id="group-name"
            v-model="groupNameInput"
            autocomplete="off"
            placeholder="Например, Учебная группа"
            :disabled="!isConnected"
          />
          <label class="checkbox-field">
            <input v-model="isPrivateGroup" type="checkbox" :disabled="!isConnected" />
            Приватная группа
          </label>
          <input
            v-if="isPrivateGroup"
            v-model="createGroupPassword"
            type="password"
            autocomplete="new-password"
            placeholder="Пароль группы"
            aria-label="Пароль новой группы"
            :disabled="!isConnected"
          />
          <button type="button" :disabled="!isConnected || !groupNameInput.trim() || (isPrivateGroup && !createGroupPassword)" @click="createGroup">Создать группу</button>

          <label for="group-search-name">Имя для поиска</label>
          <input
            id="group-search-name"
            v-model="groupSearchName"
            autocomplete="off"
            placeholder="Пустое имя — все группы"
            :disabled="!isConnected"
          />
          <label for="group-search-offset">Offset</label>
          <input
            id="group-search-offset"
            v-model.number="groupSearchOffset"
            type="number"
            min="0"
            step="1"
            :disabled="!isConnected"
          />
          <button type="button" :disabled="!isConnected" @click="findGroups">Найти группы</button>

          <label for="active-group">Активная группа</label>
          <select id="active-group" v-model="activeGroup" :disabled="!isConnected || groups.length === 0">
            <option value="">Выберите группу</option>
            <option v-for="group in groups" :key="group.groupId" :value="group.groupId">
              {{ group.groupName }} · {{ group.isPrivate ? 'приватная' : 'открытая' }}
            </option>
          </select>
          <div class="group-actions">
            <button type="button" :disabled="!isConnected || !activeGroup" @click="leaveActiveGroup">Выйти из группы</button>
          </div>

          <div class="history-tools" aria-label="Загрузка истории">
            <div class="group-tools-heading">ИСТОРИЯ ПЕРЕПИСКИ</div>
            <label for="history-peer-username">История с собеседником</label>
            <input
              id="history-peer-username"
              v-model="historyPeerUsername"
              autocomplete="off"
              placeholder="Имя пользователя"
              :disabled="!isConnected"
            />
            <button type="button" :disabled="!isConnected || !historyPeerUsername.trim() || historyLoading" @click="loadDirectHistory">Загрузить историю переписки</button>
            <button type="button" :disabled="!isConnected || !activeGroup || historyLoading" @click="loadGroupHistory">Загрузить историю группы</button>
            <button v-if="historyHasMore" type="button" :disabled="!isConnected || historyLoading" @click="loadOlderHistory">
              {{ historyLoading ? 'Загружаем…' : 'Загрузить более ранние сообщения' }}
            </button>
          </div>
        </section>
      </details>
      <div class="connection-status" :class="`status-${status}`" role="status" aria-live="polite">
        <span class="status-dot" aria-hidden="true" />
        <span>{{ statusLabel }}</span>
      </div>
    </header>

    <main id="top" class="workspace">
      <aside class="setup-card">
        <div class="card-eyebrow"><span>01</span> НАЧАЛО РАБОТЫ</div>
        <h1>Подключение</h1>
        <p class="card-description">{{ authMode === 'login' ? 'Войдите в существующую учётную запись.' : 'Создайте учётную запись и сразу войдите.' }}</p>

        <div class="auth-mode-switch" role="group" aria-label="Режим учётной записи">
          <button type="button" :class="{ active: authMode === 'login' }" :disabled="isConnecting || isConnected" @click="setAuthMode('login')">Вход</button>
          <button type="button" :class="{ active: authMode === 'signup' }" :disabled="isConnecting || isConnected" @click="setAuthMode('signup')">Регистрация</button>
        </div>

        <form class="connect-form" @submit.prevent="isConnected ? disconnect() : connect()">
          <label for="username">Ваше имя</label>
          <div class="input-with-icon">
            <span class="input-icon" aria-hidden="true">@</span>
            <input
              id="username"
              v-model="username"
              autocomplete="nickname"
              maxlength="40"
              placeholder="например, vlad"
              :disabled="isConnecting || isConnected"
            />
          </div>

          <label for="password">Пароль</label>
          <input
            id="password"
            v-model="password"
            type="password"
            :autocomplete="authMode === 'signup' ? 'new-password' : 'current-password'"
            placeholder="Введите пароль"
            :disabled="isConnecting || isConnected"
          />
          <p v-if="authMode === 'login'" class="field-hint">Демо-пользователи: vlad, alisa, bob, max, kate, john. Пароль: 123</p>
          <p v-else class="field-hint">Новая учётная запись будет храниться до перезапуска сервера.</p>

          <label v-if="isConnected" for="user-id">Ваш ID для сообщений</label>
          <input v-if="isConnected" id="user-id" :value="userId" readonly @focus="$event.target.select()" />
          <p v-if="isConnected" class="field-hint">Передайте этот ID собеседнику для личной переписки.</p>

          <button class="connect-button" :class="{ 'is-disconnect': isConnected }" type="submit" :disabled="isConnecting">
            <span v-if="isConnecting" class="button-spinner" />
            <span v-else class="button-indicator" />
            {{ isConnected ? 'Отключиться' : status === 'disconnecting' ? 'Отключаемся…' : status === 'authenticating' ? 'Проверяем вход…' : status === 'connecting' ? 'Подключаемся…' : authMode === 'signup' ? 'Создать аккаунт' : 'Войти' }}
          </button>
        </form>

      </aside>

      <section class="chat-card" aria-label="Переписка">
      

        <div v-if="messages.length === 0" class="empty-state">
          <div class="empty-illustration" aria-hidden="true">
            <span class="bubble bubble-one" />
            <span class="bubble bubble-two" />
            <span class="bubble bubble-three">···</span>
          </div>
        </div>

        <div v-else ref="messageList" class="message-list" aria-live="polite" aria-relevant="additions">
          <template v-for="message in messages" :key="message.id">
            <div v-if="message.kind === 'system' || message.kind === 'error'" class="system-message" :class="`system-${message.kind}`">
              <span v-if="message.kind === 'error'" aria-hidden="true">!</span>
              {{ message.content }}
              <time>{{ formatTime(message.time) }}</time>
            </div>

            <article v-else class="message-row" :class="`message-${message.kind}`">
              <div v-if="message.kind === 'incoming'" class="message-avatar" aria-hidden="true">{{ message.sender.charAt(0).toUpperCase() }}</div>
              <div class="message-body">
                <div class="message-meta">
                  <span>{{ message.groupId ? (message.kind === 'outgoing' ? `Вы · ${message.groupName}` : `${message.sender} · ${message.groupName}`) : (message.kind === 'outgoing' ? (message.isBroadcast ? 'Вы · всем' : `Вы → ${message.recipient}`) : (message.isBroadcast ? `${message.sender} · всем` : message.sender)) }}</span>
                  <time>{{ formatTime(message.time) }}</time>
                </div>
                <p class="message-bubble">{{ message.content }}</p>
              </div>
            </article>
          </template>
        </div>

        <form class="composer" @submit.prevent="sendMessage">
          <label class="recipient-field" for="recipient">
            <span>ID получателя</span>
            <input
              id="recipient"
              v-model="recipient"
              autocomplete="off"
              placeholder="UUID получателя"
              :disabled="!isConnected"
            />
          </label>

          <div class="composer-row">
            <textarea
              v-model="draft"
              aria-label="Текст сообщения"
              placeholder="Напишите сообщение…"
              rows="1"
              :disabled="!isConnected"
              @keydown.enter.exact.prevent="sendMessage"
            />
            <button
              class="group-send-button"
              type="button"
              :disabled="!isConnected || !activeGroup || !draft.trim()"
              :aria-label="activeGroup ? `Отправить сообщение в группу ${getGroupName(activeGroup)}` : 'Выберите группу для отправки сообщения'"
              title="Отправить сообщение в выбранную группу"
              @click="sendGroupMessage"
            >
              <span class="group-send-label">В группу</span>
              <span class="group-send-short">Группа</span>
            </button>
            <button
              class="broadcast-button"
              type="button"
              :disabled="!isConnected || !draft.trim()"
              aria-label="Отправить сообщение всем пользователям"
              title="Отправить сообщение всем подключённым пользователям"
              @click="sendToAll"
            >
              <span class="broadcast-label">Отправить всем</span>
              <span class="broadcast-short">Всем</span>
            </button>
            <button class="send-button" type="submit" :disabled="!isConnected || !recipient.trim() || !draft.trim()" aria-label="Отправить сообщение">
              <span>Отправить</span>
              <span class="send-arrow" aria-hidden="true">↗</span>
            </button>
          </div>
          <p class="composer-hint">
            {{ isConnected ? 'Enter — отправить · Shift + Enter — новая строка' : 'Подключитесь, чтобы начать переписку' }}
          </p>
        </form>
      </section>
    </main>

    <div
      v-if="isGroupWindowOpen"
      class="group-modal-backdrop"
      role="presentation"
      @click.self="closeGroupWindow"
      @keydown.esc="closeGroupWindow"
    >
      <section class="group-modal" role="dialog" aria-modal="true" aria-labelledby="group-modal-title">
        <header class="group-modal-header">
          <div>
            <div class="card-eyebrow">ПОИСК ГРУПП</div>
            <h2 id="group-modal-title">Найденные группы</h2>
          </div>
          <button class="group-modal-close" type="button" aria-label="Закрыть окно групп" @click="closeGroupWindow">×</button>
        </header>

        <p v-if="groupSearchResults.length === 0" class="group-modal-empty">Группы не найдены.</p>
        <div v-else class="group-modal-list" aria-live="polite">
          <article v-for="group in groupSearchResults" :key="group.groupId" class="group-modal-row">
            <div class="group-modal-details">
              <strong>{{ group.groupName }}</strong>
              <span class="group-privacy-badge" :class="{ private: group.isPrivate }">
                {{ group.isPrivate ? 'Приватная' : 'Открытая' }}
              </span>
            </div>
            <button type="button" :disabled="isGroupJoinPending(group.groupId)" @click="selectGroupToJoin(group)">
              {{ group.isPrivate ? 'Выбрать' : 'Вступить' }}
            </button>
          </article>
        </div>

        <form v-if="selectedJoinGroup" class="private-join-form" @submit.prevent="joinSelectedGroup">
          <label for="join-group-password">Пароль группы «{{ selectedJoinGroup.groupName }}»</label>
          <input
            id="join-group-password"
            v-model="joinGroupPassword"
            type="password"
            autocomplete="current-password"
            placeholder="Введите пароль"
            autofocus
          />
          <div class="private-join-actions">
            <button type="submit" :disabled="!joinGroupPassword || isGroupJoinPending(selectedJoinGroup.groupId)">Вступить в группу</button>
            <button type="button" @click="cancelGroupSelection">Отмена</button>
          </div>
        </form>

        <p v-if="groupWindowError" class="group-modal-error" role="alert">{{ groupWindowError }}</p>
      </section>
    </div>
  </div>
</template>
