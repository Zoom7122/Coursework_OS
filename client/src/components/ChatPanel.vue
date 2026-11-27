<script setup>
import { nextTick, ref } from 'vue'
import { isValidUuid } from '../utils/uuid.js'

const props = defineProps({
  isConnected: { type: Boolean, required: true },
  username: { type: String, required: true },
  activeGroup: { type: String, required: true },
  activeGroupName: { type: String, required: true },
  sendCommand: { type: Function, required: true },
  getGroupName: { type: Function, required: true },
})

const messages = ref([])
const recipient = ref('')
const draft = ref('')
const messageList = ref(null)
let nextMessageId = 0

/** Adds a local status or error event to the conversation. */
function addSystemMessage(content, kind = 'system') {
  messages.value.push({ id: nextMessageId++, kind, content, time: new Date() })
  scrollToLatest()
}

/** Adds an incoming or outgoing text message and ignores duplicate server IDs. */
function addChatMessage(message) {
  if (message.messageId && messages.value.some(existing => existing.messageId === message.messageId)) return
  messages.value.push({
    id: message.id ?? message.messageId ?? nextMessageId++,
    messageId: message.messageId || null,
    kind: message.kind,
    sender: message.sender || 'Неизвестный пользователь',
    recipient: message.recipient,
    groupId: message.groupId,
    groupName: message.groupName,
    isBroadcast: message.isBroadcast,
    content: message.content || '',
    time: new Date(message.sentAt || message.time || Date.now()),
    isHistory: Boolean(message.isHistory),
  })
  scrollToLatest()
}

/** Sends a direct text message to the recipient ID entered in the composer. */
function sendMessage() {
  const cleanRecipient = recipient.value.trim()
  const content = draft.value.trim()
  if (!props.isConnected) return addSystemMessage('Сначала подключитесь к серверу.', 'error')
  if (!cleanRecipient || !content) return
  if (!isValidUuid(cleanRecipient)) return addSystemMessage('Укажите корректный ID получателя.', 'error')
  try {
    props.sendCommand('SEND_MESSAGE', {
      recipientId: cleanRecipient,
      deliveryMode: 'DIRECT',
      contentType: 'TEXT',
      content,
    })
    addChatMessage({ kind: 'outgoing', sender: props.username.trim(), recipient: cleanRecipient, content })
    draft.value = ''
  } catch {
    addSystemMessage('Сообщение не удалось отправить.', 'error')
  }
}

/** Sends the draft message to all users connected to the server. */
function sendToAll() {
  const content = draft.value.trim()
  if (!props.isConnected) return addSystemMessage('Сначала подключитесь к серверу.', 'error')
  if (!content) return
  try {
    props.sendCommand('SEND_MESSAGE', {
      recipientId: null,
      deliveryMode: 'BROADCAST',
      contentType: 'TEXT',
      content,
    })
    addChatMessage({ kind: 'outgoing', sender: props.username.trim(), isBroadcast: true, content })
    draft.value = ''
  } catch {
    addSystemMessage('Сообщение не удалось отправить всем.', 'error')
  }
}

/** Sends the draft message to the group selected in the group panel. */
function sendGroupMessage() {
  const content = draft.value.trim()
  if (!props.isConnected) return addSystemMessage('Сначала подключитесь к серверу.', 'error')
  if (!props.activeGroup || !content) return
  try {
    props.sendCommand('SEND_GROUP_MESSAGE', { groupId: props.activeGroup, content })
    draft.value = ''
  } catch {
    addSystemMessage('Сообщение группе не удалось отправить.', 'error')
  }
}

/** Prepends a chronological history page while preserving the current scroll position. */
async function addHistoryPage(target, payload) {
  const records = Array.isArray(payload.messages) ? payload.messages : []
  const knownIds = new Set(messages.value.map(message => message.messageId).filter(Boolean))
  const page = records
    .filter(message => !message.messageId || !knownIds.has(message.messageId))
    .map(message => ({
      messageId: message.messageId || null,
      kind: message.sender?.username === props.username.trim() ? 'outgoing' : 'incoming',
      sender: message.sender?.username || 'Неизвестный пользователь',
      recipient: target.peerUsername,
      groupId: message.groupId,
      groupName: message.groupId ? props.getGroupName(message.groupId) : undefined,
      content: message.content || '',
      sentAt: message.sentAt,
      isHistory: true,
    }))
  const previousHeight = messageList.value?.scrollHeight || 0
  messages.value = [...page, ...messages.value]
  await nextTick()
  if (previousHeight && messageList.value) restoreScroll(previousHeight)
  else scrollToLatest()
}

/** Scrolls to the newest chat item after Vue updates the message list. */
async function scrollToLatest() {
  await nextTick()
  if (messageList.value) messageList.value.scrollTop = messageList.value.scrollHeight
}

/** Keeps the same visible chat item after older history is prepended. */
function restoreScroll(previousHeight) {
  if (previousHeight && messageList.value) {
    messageList.value.scrollTop += messageList.value.scrollHeight - previousHeight
  }
}

/** Removes older history before a different conversation is requested. */
function clearHistory() {
  messages.value = messages.value.filter(message => !message.isHistory)
}

/** Formats a message timestamp for display in the chat. */
function formatTime(date) {
  return new Intl.DateTimeFormat('ru-RU', {
    hour: '2-digit',
    minute: '2-digit',
  }).format(date)
}

defineExpose({ addSystemMessage, addChatMessage, addHistoryPage, clearHistory })
</script>

<template>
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
          :disabled="!props.isConnected"
        />
      </label>

      <div class="composer-row">
        <textarea
          v-model="draft"
          aria-label="Текст сообщения"
          rows="1"
          :disabled="!props.isConnected"
          @keydown.enter.exact.prevent="sendMessage"
        />
        <button
          class="group-send-button"
          type="button"
          :disabled="!props.isConnected || !props.activeGroup || !draft.trim()"
          :aria-label="props.activeGroup ? `Отправить сообщение в группу ${props.activeGroupName}` : 'Выберите группу для отправки сообщения'"
          title="Отправить сообщение в выбранную группу"
          @click="sendGroupMessage"
        >
          <span class="group-send-label">В группу</span>
          <span class="group-send-short">Группа</span>
        </button>
        <button
          class="broadcast-button"
          type="button"
          :disabled="!props.isConnected || !draft.trim()"
          aria-label="Отправить сообщение всем пользователям"
          title="Отправить сообщение всем подключённым пользователям"
          @click="sendToAll"
        >
          <span class="broadcast-label">Отправить всем</span>
          <span class="broadcast-short">Всем</span>
        </button>
        <button class="send-button" type="submit" :disabled="!props.isConnected || !recipient.trim() || !draft.trim()" aria-label="Отправить сообщение">
          <span>Отправить</span>
          <span class="send-arrow" aria-hidden="true">↗</span>
        </button>
      </div>
    </form>
  </section>
</template>

<style scoped>
.online-label span { width: 8px; height: 8px; flex: 0 0 auto; border-radius: 50%; background: #626a77; }

.online-label span { background: var(--green); box-shadow: 0 0 14px rgba(84, 214, 162, 0.55); }

.chat-card { border: 1px solid rgba(255, 255, 255, 0.035); border-radius: 22px; background: linear-gradient(160deg, rgba(25, 29, 37, 0.97), rgba(18, 21, 27, 0.98)); box-shadow: 0 24px 70px rgba(0, 0, 0, 0.22); }

.recipient-field input {
  width: 100%;
  height: 43px;
  border: 1px solid transparent;
  border-radius: 11px;
  outline: none;
  background: #101319;
  color: #e8eaf0;
  font-size: 12px;
  box-shadow: inset 0 1px 5px rgba(0, 0, 0, 0.2);
  transition: background 0.18s, box-shadow 0.18s;
}

.recipient-field input::placeholder, .composer textarea::placeholder { color: #596271; }

.recipient-field input:focus, .composer textarea:focus { background: #141821; box-shadow: 0 0 0 3px rgba(139, 124, 255, 0.14); }

.chat-card { display: flex; min-height: 680px; flex-direction: column; overflow: hidden; }

.chat-header { display: flex; min-height: 88px; align-items: center; justify-content: space-between; padding: 18px 25px; box-shadow: 0 1px 0 rgba(255, 255, 255, 0.04); }

.chat-heading { display: flex; align-items: center; gap: 13px; }

.chat-avatar, .message-avatar { display: grid; flex: 0 0 auto; place-items: center; border-radius: 14px; background: #20242d; color: #929aa8; font: 700 15px 'Manrope', sans-serif; }

.chat-avatar { width: 43px; height: 43px; font-size: 17px; transition: background 0.2s, color 0.2s; }

.chat-avatar.avatar-active { background: #27233d; color: #b9afff; }

.chat-header .card-eyebrow { margin: 0 0 4px; }

.chat-header h2 { margin: 0; color: #e7e8ef; font: 700 15px 'Manrope', sans-serif; letter-spacing: -0.3px; }

.online-label { display: inline-flex; align-items: center; gap: 8px; padding: 8px 11px; border-radius: 20px; background: rgba(84, 214, 162, 0.06); color: #78c9a9; font-size: 10px; font-weight: 600; }

.online-label span { width: 6px; height: 6px; }

.empty-state { display: flex; flex: 1; flex-direction: column; align-items: center; justify-content: center; min-height: 310px; padding: 30px; color: var(--muted); text-align: center; }

.empty-illustration { position: relative; width: 110px; height: 85px; margin-bottom: 19px; filter: drop-shadow(0 10px 25px rgba(0, 0, 0, 0.25)); }

.bubble { position: absolute; display: block; border-radius: 16px; background: #212530; }

.bubble-one { top: 4px; left: 14px; width: 67px; height: 45px; transform: rotate(-7deg); }

.bubble-two { right: 6px; bottom: 9px; width: 61px; height: 40px; background: #2b2841; transform: rotate(6deg); }

.bubble-three { position: absolute; top: 12px; right: 17px; color: #9991d6; font: 700 14px 'Manrope', sans-serif; letter-spacing: 2px; }

.empty-state h3 { margin-bottom: 7px; color: #d5d7e0; font: 700 14px 'Manrope', sans-serif; }

.empty-state p { max-width: 250px; margin: 0; color: #747d8a; font-size: 11px; line-height: 1.65; }

.message-list { display: flex; flex: 1; flex-direction: column; gap: 16px; min-height: 310px; max-height: 480px; overflow-y: auto; padding: 23px 27px; scrollbar-color: #343947 transparent; scrollbar-width: thin; }

.message-row { display: flex; align-items: flex-end; gap: 9px; max-width: 82%; }

.message-outgoing { align-self: flex-end; justify-content: flex-end; }

.message-incoming { align-self: flex-start; }

.message-avatar { width: 27px; height: 27px; border-radius: 9px; background: #20242d; color: #a0a7b3; font-size: 10px; }

.message-body { min-width: 0; }

.message-meta { display: flex; align-items: center; gap: 8px; margin: 0 2px 6px; color: #8a93a1; font-size: 9px; }

.message-outgoing .message-meta { justify-content: flex-end; }

.message-meta time, .system-message time { color: #646d7a; font-size: 9px; }

.message-bubble { margin: 0; padding: 11px 14px; border-radius: 14px 14px 14px 4px; background: #20242c; color: #d2d5dd; font-size: 12px; line-height: 1.6; overflow-wrap: anywhere; white-space: pre-wrap; }

.message-outgoing .message-bubble { border-radius: 14px 14px 4px 14px; background: #302c4a; color: #e1deff; }

.system-message { display: flex; align-items: center; gap: 7px; align-self: center; max-width: 92%; padding: 7px 11px; border-radius: 20px; background: #181b21; color: #858e9b; font-size: 9px; line-height: 1.45; text-align: center; }

.system-message time { flex: 0 0 auto; }

.system-error { background: #2b1b20; color: #ed9ca2; }

.composer { padding: 15px 22px 17px; background: #14171d; box-shadow: 0 -1px 0 rgba(255, 255, 255, 0.045); }

.recipient-field { display: flex; align-items: center; gap: 9px; margin-bottom: 10px; }

.recipient-field > span { color: #818a98; font-size: 10px; font-weight: 700; }

.recipient-field input { width: 300px; max-width: 100%; height: 31px; padding: 0 10px; border-radius: 9px; font-size: 11px; }

.recipient-field input:disabled { color: #69727e; background: #171a20; }

.composer-row { display: flex; align-items: flex-end; gap: 9px; }

.composer textarea { width: 100%; min-height: 41px; max-height: 110px; resize: vertical; padding: 11px 13px; border: 1px solid transparent; border-radius: 12px; outline: none; background: #0f1217; color: #e4e6ec; font-size: 11px; line-height: 1.5; box-shadow: inset 0 1px 5px rgba(0, 0, 0, 0.22); transition: background 0.18s, box-shadow 0.18s; }

.composer textarea:disabled { color: #747d89; background: #181b21; }

.broadcast-button, .group-send-button { display: inline-flex; flex: 0 0 auto; align-items: center; justify-content: center; height: 41px; padding: 0 12px; border: 0; border-radius: 10px; background: #20232d; color: #c3bcff; font-size: 10px; font-weight: 700; transition: background 0.18s, color 0.18s; }

.broadcast-button:hover:not(:disabled), .group-send-button:hover:not(:disabled) { background: #2a293c; color: #efedff; }

.broadcast-button:disabled, .group-send-button:disabled { background: #1a1d23; color: #646d79; }

.broadcast-short, .group-send-short { display: none; }

.send-button { display: inline-flex; flex: 0 0 auto; align-items: center; gap: 10px; height: 41px; padding: 0 13px; border: 0; border-radius: 10px; background: linear-gradient(110deg, #897aff, #7061e6); color: #fff; font-size: 10px; font-weight: 750; box-shadow: 0 6px 20px rgba(116, 97, 240, 0.19); transition: filter 0.18s, transform 0.18s; }

.send-button:hover:not(:disabled) { filter: brightness(1.1); transform: translateY(-1px); }

.send-button:disabled { background: #393b49; color: #85899a; box-shadow: none; }

.send-arrow { font-size: 15px; font-weight: 500; }

.composer-hint { margin: 8px 0 0; color: #656e7b; font-size: 9px; }
</style>
