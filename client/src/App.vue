<script setup>
import { computed, nextTick, onUnmounted, ref } from 'vue'

const wsUrl = ref(import.meta.env.VITE_WS_URL || 'ws://localhost:5000/ws')
const username = ref('')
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

const isConnected = computed(() => isRegistered.value)
const isConnecting = computed(() => ['connecting', 'authenticating'].includes(status.value))
const statusLabel = computed(() => {
  if (status.value === 'connected') {
    return `WebSocket установлен · ${username.value.trim()}`
  }

  return {
    disconnected: 'WebSocket отключён',
    connecting: 'Подключаемся к серверу…',
    authenticating: 'WebSocket установлен · проверяем вход',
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

/** Parses a server response and updates the connection or conversation state. */
function handleServerMessage(connection, event) {
  let response

  try {
    response = JSON.parse(event.data)
  } catch {
    addSystemMessage('Сервер прислал сообщение в неизвестном формате.', 'error')
    return
  }

  if (response.type === 'CONNECT_OK') {
    if (socket.value !== connection) return
    isRegistered.value = true
    status.value = 'connected'
    password.value = ''
    addSystemMessage(`Вы подключились как ${username.value.trim()}.`)
    return
  }

  if (response.type === 'NEW_MESSAGE') {
    const isBroadcastFromSelf = response.isBroadcast
      && response.sender === username.value.trim()
    addChatMessage({
      kind: isBroadcastFromSelf ? 'outgoing' : 'incoming',
      sender: response.sender || 'Неизвестный пользователь',
      isBroadcast: Boolean(response.isBroadcast),
      content: response.content || '',
    })
    return
  }

  if (response.type === 'GROUP_MESSAGE') {
    addChatMessage({
      kind: response.sender === username.value.trim() ? 'outgoing' : 'incoming',
      sender: response.sender || 'Неизвестный пользователь',
      groupName: response.groupName,
      content: response.content || '',
    })
    return
  }

  if (response.type === 'GROUP_CREATED' || response.type === 'GROUP_JOINED') {
    const joinedGroup = response.groupName
    if (joinedGroup && !groups.value.includes(joinedGroup)) {
      groups.value.push(joinedGroup)
    }
    if (joinedGroup) {
      groupName.value = joinedGroup
      activeGroup.value = joinedGroup
      addSystemMessage(
        response.type === 'GROUP_CREATED'
          ? `Группа «${joinedGroup}» создана.`
          : `Вы вступили в группу «${joinedGroup}».`,
      )
    }
    return
  }

  if (response.type === 'GROUP_LEFT') {
    const leftGroup = response.groupName
    groups.value = groups.value.filter(name => name !== leftGroup)
    if (activeGroup.value === leftGroup) activeGroup.value = groups.value[0] || ''
    addSystemMessage(`Вы вышли из группы «${leftGroup}».`)
    return
  }

  if (response.type === 'ERROR') {
    addSystemMessage(response.message || 'Сервер сообщил об ошибке.', 'error')
    if (!isRegistered.value && socket.value === connection) {
      socket.value = null
      status.value = 'auth-error'
      connection.close(1000, 'Registration failed')
    }
    return
  }

  addSystemMessage('Получен неизвестный ответ сервера.', 'error')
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

  if (socket.value?.readyState === WebSocket.OPEN || socket.value?.readyState === WebSocket.CONNECTING) {
    return
  }

  status.value = 'connecting'
  isRegistered.value = false

  try {
    const connection = new WebSocket(cleanUrl)
    socket.value = connection

    connection.addEventListener('open', () => {
      if (socket.value !== connection) {
        connection.close(1000, 'Connection cancelled')
        return
      }

      status.value = 'authenticating'
      connection.send(JSON.stringify({
        type: 'CONNECT',
        username: cleanUsername,
        password: cleanPassword,
      }))
    })

    connection.addEventListener('message', event => handleServerMessage(connection, event))
    connection.addEventListener('error', () => {
      if (socket.value === connection) {
        status.value = 'error'
        addSystemMessage('Не удалось подключиться. Проверьте адрес и запущен ли сервер.', 'error')
      }
    })
    connection.addEventListener('close', () => {
      if (socket.value !== connection) return

      const wasRegistered = isRegistered.value
      socket.value = null
      isRegistered.value = false
      if (status.value !== 'error') status.value = 'disconnected'
      if (wasRegistered) {
        groups.value = []
        activeGroup.value = ''
        groupName.value = ''
        addSystemMessage('Соединение с сервером закрыто.')
      }
    })
  } catch {
    socket.value = null
    status.value = 'error'
    addSystemMessage('Не удалось открыть WebSocket. Проверьте адрес.', 'error')
  }
}

/** Closes the current WebSocket connection. */
function disconnect() {
  const connection = socket.value
  if (!connection) return

  socket.value = null
  isRegistered.value = false
  status.value = 'disconnected'
  groups.value = []
  activeGroup.value = ''
  groupName.value = ''
  addSystemMessage('Вы отключились от чата.')

  if (connection.readyState === WebSocket.OPEN) {
    connection.close(1000, 'Client disconnected')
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

  try {
    connection.send(JSON.stringify({
      type: 'SEND_MESSAGE',
      recipient: cleanRecipient,
      content,
    }))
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
    connection.send(JSON.stringify({
      type: 'SEND_TO_ALL',
      content,
    }))
    draft.value = ''
  } catch {
    addSystemMessage('Сообщение не удалось отправить всем.', 'error')
  }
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
    connection.send(JSON.stringify({ type, groupName: cleanGroupName }))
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
    connection.send(JSON.stringify({
      type: 'SEND_GROUP_MESSAGE',
      groupName: activeGroup.value,
      content,
    }))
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
  if (connection?.readyState === WebSocket.OPEN) connection.close()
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

          <button class="connect-button" :class="{ 'is-disconnect': isConnected }" type="submit" :disabled="isConnecting">
            <span v-if="isConnecting" class="button-spinner" />
            <span v-else class="button-indicator" />
            {{ isConnected ? 'Отключиться' : status === 'authenticating' ? 'Проверяем вход…' : status === 'connecting' ? 'Подключаемся…' : 'Подключиться' }}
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
            <span>Кому</span>
            <input
              id="recipient"
              v-model="recipient"
              autocomplete="off"
              placeholder="имя пользователя"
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
