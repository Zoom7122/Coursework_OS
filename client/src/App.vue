<script setup>
import { computed, nextTick, onUnmounted, ref } from 'vue'

const wsUrl = ref(import.meta.env.VITE_WS_URL || 'ws://localhost:5000/ws')
const username = ref('')
const recipient = ref('')
const draft = ref('')
const status = ref('disconnected')
const socket = ref(null)
const isRegistered = ref(false)
const messages = ref([])
const messageList = ref(null)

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
    addSystemMessage(`Вы подключились как ${username.value.trim()}.`)
    return
  }

  if (response.type === 'NEW_MESSAGE') {
    addChatMessage({
      kind: 'incoming',
      sender: response.sender || 'Неизвестный пользователь',
      content: response.content || '',
    })
    return
  }

  if (response.type === 'ERROR') {
    addSystemMessage(response.message || 'Сервер сообщил об ошибке.', 'error')
    if (!isRegistered.value && socket.value === connection) {
      socket.value = null
      status.value = 'error'
      connection.close(1000, 'Registration failed')
    }
    return
  }

  addSystemMessage('Получен неизвестный ответ сервера.', 'error')
}

/** Opens a WebSocket and registers the chosen username with the server. */
function connect() {
  const cleanUsername = username.value.trim()
  const cleanUrl = wsUrl.value.trim()

  if (!cleanUsername || !cleanUrl) {
    addSystemMessage('Укажите имя пользователя и адрес WebSocket.', 'error')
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

      connection.send(JSON.stringify({
        type: 'CONNECT',
        username: cleanUsername,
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
      if (wasRegistered) addSystemMessage('Соединение с сервером закрыто.')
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
        <span class="status-dot" />
        {{ statusLabel }}
      


    <main id="top" class="workspace">
      <aside class="setup-card">
        <div class="card-eyebrow"><span>01</span> НАЧАЛО РАБОТЫ</div>
        <h1>Подключение</h1>
        <p class="card-description">Укажите имя, под которым вас увидят другие участники.</p>

        <form class="connect-form" @submit.prevent="isConnected ? disconnect() : connect()">
          <label for="username">Ваше имя</label>
          <div class="input-with-icon">
            <span class="input-icon" aria-hidden="true">@</span>
            <input
              id="username"
              v-model="username"
              autocomplete="nickname"
              maxlength="40"
              placeholder="например, user1"
              :disabled="status === 'connecting' || isConnected"
            />
          </div>

          <label for="ws-url">Адрес WebSocket</label>
          <input
            id="ws-url"
            v-model="wsUrl"
            autocomplete="url"
            spellcheck="false"
            :disabled="isConnected"
          />
          <p class="field-hint">Обычно это ws://localhost:5000/ws</p>

          <button class="connect-button" :class="{ 'is-disconnect': isConnected }" type="submit" :disabled="status === 'connecting'">
            <span v-if="status === 'connecting'" class="button-spinner" />
            <span v-else class="button-indicator" />
            {{ isConnected ? 'Отключиться' : status === 'connecting' ? 'Подключаемся…' : 'Подключиться' }}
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
                  <span>{{ message.kind === 'outgoing' ? `Вы → ${message.recipient}` : message.sender }}</span>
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
