<script setup>
import { computed, nextTick, onUnmounted, ref } from 'vue'

const wsUrl = ref(import.meta.env.VITE_WS_URL || 'ws://localhost:5000/ws')
const username = ref('')
const userId = ref('')
const password = ref('')
const recipient = ref('')
const groupName = ref('')
const groups = ref([])
const activeGroup = ref('')
const draft = ref('')
const status = ref('disconnected')
const socket = ref(null)
const isRegistered = ref(false)
const messages = ref([])
const messageList = ref(null)
let nextMessageId = 0
let connectRequestId = null
let pendingPingId = null
let heartbeatInterval = null
let heartbeatTimeout = null
let disconnectTimeout = null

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
    authenticating: 'WebSocket установлен · проверяем вход',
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
  messages.value.push({
    id: nextMessageId++,
    kind: message.kind,
    sender: message.sender,
    recipient: message.recipient,
    groupName: message.groupName,
    isBroadcast: message.isBroadcast,
    content: message.content,
    time: new Date(),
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
      kind: 'incoming',
      sender: payload.senderUsername || 'Неизвестный пользователь',
      isBroadcast: payload.deliveryMode === 'BROADCAST',
      content: payload.content || '',
    })
    return
  }

  addChatMessage({
    kind: payload.sender === username.value.trim() ? 'outgoing' : 'incoming',
    sender: payload.sender || 'Неизвестный пользователь',
    groupName: payload.groupName,
    content: payload.content || '',
  })
}

/** Applies a group membership confirmation from the server. */
function handleGroupResponse(type, payload) {
  if (type === 'GROUP_CREATED' || type === 'GROUP_JOINED') {
    const joinedGroup = payload.groupName
    if (joinedGroup && !groups.value.includes(joinedGroup)) {
      groups.value.push(joinedGroup)
    }
    if (joinedGroup) {
      groupName.value = joinedGroup
      activeGroup.value = joinedGroup
      addSystemMessage(
        type === 'GROUP_CREATED'
          ? `Группа «${joinedGroup}» создана.`
          : `Вы вступили в группу «${joinedGroup}».`,
      )
    }
    return
  }

  if (type === 'GROUP_LEFT') {
    const leftGroup = payload.groupName
    groups.value = groups.value.filter(name => name !== leftGroup)
    if (activeGroup.value === leftGroup) activeGroup.value = groups.value[0] || ''
    addSystemMessage(`Вы вышли из группы «${leftGroup}».`)
    return
  }

}

/** Displays a protocol error and ends a rejected registration. */
function handleProtocolError(connection, payload) {
  addSystemMessage(payload.message || 'Сервер сообщил об ошибке.', 'error')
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
  } else if (['GROUP_CREATED', 'GROUP_JOINED', 'GROUP_LEFT'].includes(type)) {
    handleGroupResponse(type, payload)
  } else if (type === 'ERROR') {
    handleProtocolError(connection, payload)
  } else {
    addSystemMessage('Получен неизвестный ответ сервера.', 'error')
  }
}

/** Registers the selected user after the WebSocket handshake succeeds. */
function handleConnectionOpen(connection, cleanUsername, cleanPassword) {
  if (socket.value !== connection) {
    connection.close(1000, 'Connection cancelled')
    return
  }

  status.value = 'authenticating'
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

/** Clears connection state and timers after the WebSocket closes. */
function handleConnectionClose(connection) {
  if (socket.value !== connection) return

  const wasRegistered = isRegistered.value
  stopHeartbeat()
  clearTimeout(disconnectTimeout)
  disconnectTimeout = null
  connectRequestId = null
  socket.value = null
  isRegistered.value = false
  userId.value = ''
  if (status.value !== 'error') status.value = 'disconnected'
  if (wasRegistered) {
    groups.value = []
    activeGroup.value = ''
    groupName.value = ''
    addSystemMessage('Соединение с сервером закрыто.')
  }
}

/** Attaches the protocol and lifecycle event handlers to a WebSocket. */
function attachConnectionHandlers(connection, cleanUsername, cleanPassword) {
  connection.addEventListener('open', () => handleConnectionOpen(connection, cleanUsername, cleanPassword))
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
  const cleanUrl = wsUrl.value.trim()

  if (!cleanUsername || !cleanPassword || !cleanUrl) {
    addSystemMessage('Укажите имя пользователя, пароль и адрес WebSocket.', 'error')
    return
  }

  if (socket.value?.readyState === WebSocket.OPEN || socket.value?.readyState === WebSocket.CONNECTING) return

  status.value = 'connecting'
  isRegistered.value = false

  try {
    const connection = new WebSocket(cleanUrl)
    socket.value = connection
    attachConnectionHandlers(connection, cleanUsername, cleanPassword)
  } catch {
    socket.value = null
    status.value = 'error'
    addSystemMessage('Не удалось открыть WebSocket. Проверьте адрес.', 'error')
  }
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
  activeGroup.value = ''
  groupName.value = ''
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

/** Sends a create, join, or leave command for the entered group name. */
function sendGroupCommand(type) {
  const connection = socket.value
  const cleanGroupName = groupName.value.trim()

  if (!isRegistered.value || connection?.readyState !== WebSocket.OPEN) {
    addSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }

  if (!cleanGroupName) {
    addSystemMessage('Введите название группы.', 'error')
    return
  }

  try {
    sendProtocolMessage(connection, type, { groupName: cleanGroupName })
  } catch {
    addSystemMessage('Команду группы не удалось отправить.', 'error')
  }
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
      groupName: activeGroup.value,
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
      <div class="connection-status" :class="`status-${status}`" role="status" aria-live="polite">
        <span class="status-dot" aria-hidden="true" />
        <span>{{ statusLabel }}</span>
      </div>
    </header>

    <main id="top" class="workspace">
      <aside class="setup-card">
        <div class="card-eyebrow"><span>01</span> НАЧАЛО РАБОТЫ</div>
        <h1>Подключение</h1>
        <p class="card-description">Войдите под одной из тестовых учётных записей.</p>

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
            autocomplete="current-password"
            placeholder="Введите пароль"
            :disabled="isConnecting || isConnected"
          />
          <p class="field-hint">Пользователи: vlad, alisa, bob, max, kate, john. Пароль: 123</p>

          <label for="ws-url">Адрес WebSocket</label>
          <input
            id="ws-url"
            v-model="wsUrl"
            autocomplete="url"
            spellcheck="false"
            :disabled="isConnecting || isConnected"
          />
          <p class="field-hint">Обычно это ws://localhost:5000/ws</p>

          <label v-if="isConnected" for="user-id">Ваш ID для сообщений</label>
          <input v-if="isConnected" id="user-id" :value="userId" readonly @focus="$event.target.select()" />
          <p v-if="isConnected" class="field-hint">Передайте этот ID собеседнику для личной переписки.</p>

          <button class="connect-button" :class="{ 'is-disconnect': isConnected }" type="submit" :disabled="isConnecting">
            <span v-if="isConnecting" class="button-spinner" />
            <span v-else class="button-indicator" />
            {{ isConnected ? 'Отключиться' : status === 'disconnecting' ? 'Отключаемся…' : status === 'authenticating' ? 'Проверяем вход…' : status === 'connecting' ? 'Подключаемся…' : 'Подключиться' }}
          </button>
        </form>

        <section class="group-tools" aria-label="Управление группами">
          <div class="group-tools-heading">ГРУППЫ</div>
          <label for="group-name">Название группы</label>
          <input
            id="group-name"
            v-model="groupName"
            autocomplete="off"
            placeholder="например, friends"
            :disabled="!isConnected"
          />
          <div class="group-actions">
            <button type="button" :disabled="!isConnected || !groupName.trim()" @click="sendGroupCommand('CREATE_GROUP')">Создать</button>
            <button type="button" :disabled="!isConnected || !groupName.trim()" @click="sendGroupCommand('JOIN_GROUP')">Вступить</button>
            <button type="button" :disabled="!isConnected || !groupName.trim()" @click="sendGroupCommand('LEAVE_GROUP')">Выйти</button>
          </div>
          <label for="active-group">Активная группа</label>
          <select id="active-group" v-model="activeGroup" :disabled="!isConnected || groups.length === 0">
            <option value="">Выберите группу</option>
            <option v-for="name in groups" :key="name" :value="name">{{ name }}</option>
          </select>
        </section>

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
                  <span>{{ message.groupName ? (message.kind === 'outgoing' ? `Вы · ${message.groupName}` : `${message.sender} · ${message.groupName}`) : (message.kind === 'outgoing' ? (message.isBroadcast ? 'Вы · всем' : `Вы → ${message.recipient}`) : (message.isBroadcast ? `${message.sender} · всем` : message.sender)) }}</span>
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
              :aria-label="activeGroup ? `Отправить сообщение в группу ${activeGroup}` : 'Выберите группу для отправки сообщения'"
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
  </div>
</template>
