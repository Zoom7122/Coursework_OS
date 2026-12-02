<script setup>
import { nextTick, ref } from 'vue'
import { isValidUuid } from '../utils/uuid.js'

const MAX_FILE_SIZE_BYTES = 25 * 1024 * 1024

const props = defineProps({
  isConnected: { type: Boolean, required: true },
  username: { type: String, required: true },
  activeGroup: { type: String, required: true },
  activeGroupName: { type: String, required: true },
  fileAccessToken: { type: String, required: true },
  sendCommand: { type: Function, required: true },
  getGroupName: { type: Function, required: true },
})

const messages = ref([])
const recipient = ref('')
const draft = ref('')
const messageList = ref(null)
const fileInput = ref(null)
const selectedFile = ref(null)
const isUploadingFile = ref(false)
const downloadingFileIds = ref(new Set())
let nextMessageId = 0

/** Adds a local status or error event to the conversation. */
function addSystemMessage(content, kind = 'system') {
  messages.value.push({ id: nextMessageId++, kind, content, time: new Date() })
  scrollToLatest()
}

/** Adds a chat message or attachment and ignores duplicate server IDs. */
function addChatMessage(message) {
  const messageId = message.messageId || message.fileId || null
  if (messageId && messages.value.some(existing => existing.messageId === messageId)) return
  messages.value.push({
    id: message.id ?? messageId ?? nextMessageId++,
    messageId,
    requestId: message.requestId,
    kind: message.kind,
    sender: message.sender || 'Неизвестный пользователь',
    recipient: message.recipient,
    recipientId: message.recipientId,
    groupId: message.groupId,
    groupName: message.groupName,
    isBroadcast: message.isBroadcast,
    content: message.content || '',
    fileId: message.fileId || null,
    fileName: message.fileName || '',
    sizeBytes: Number(message.sizeBytes) || 0,
    contentType: message.contentType || '',
    time: new Date(message.sentAt || message.time || Date.now()),
    isHistory: Boolean(message.isHistory),
  })
  scrollToLatest()
}

/** Sends either a direct text message or a file message with an optional caption. */
async function sendMessage() {
  const cleanRecipient = recipient.value.trim()
  const content = draft.value.trim()
  const file = selectedFile.value
  if (isUploadingFile.value) return
  if (!props.isConnected) return addSystemMessage('Сначала подключитесь к серверу.', 'error')
  if (!cleanRecipient || (!content && !file)) return
  if (!isValidUuid(cleanRecipient)) return addSystemMessage('Укажите корректный ID получателя.', 'error')

  if (file) {
    await sendAttachment({ deliveryMode: 'DIRECT', recipientId: cleanRecipient })
    return
  }

  try {
    const requestId = props.sendCommand('SEND_MESSAGE', {
      recipientId: cleanRecipient,
      deliveryMode: 'DIRECT',
      contentType: 'TEXT',
      content,
    })
    addChatMessage({
      kind: 'outgoing', sender: props.username.trim(), recipientId: cleanRecipient, requestId, content,
    })
    draft.value = ''
  } catch {
    addSystemMessage('Сообщение не удалось отправить.', 'error')
  }
}

/** Replaces the temporary recipient ID with the server-confirmed username. */
function handleMessageSent(requestId, payload) {
  if (!requestId) return
  const message = messages.value.find(item => item.requestId === requestId)
  if (!message) return

  message.messageId = payload.messageId || message.messageId
  message.recipient = payload.recipient?.username || message.recipient
  message.recipientId = payload.recipient?.userId || message.recipientId
  message.time = new Date(payload.sentAt || message.time)
  message.requestId = null
}

/** Uploads a selected file and shows it locally when the server does not echo it. */
async function sendAttachment(target) {
  const file = selectedFile.value
  if (!file || isUploadingFile.value) return
  isUploadingFile.value = true
  try {
    const uploaded = await uploadFile(file, target, draft.value.trim())
    if (target.deliveryMode === 'DIRECT') {
      addChatMessage({
        kind: 'outgoing',
        messageId: uploaded.fileId,
        fileId: uploaded.fileId,
        fileName: uploaded.fileName || file.name,
        sizeBytes: uploaded.sizeBytes ?? file.size,
        contentType: uploaded.contentType || file.type || 'application/octet-stream',
        sender: props.username.trim(),
        recipientId: target.recipientId,
        content: uploaded.caption || '',
        sentAt: uploaded.sentAt,
      })
    } else if (target.deliveryMode === 'BROADCAST') {
      addSystemMessage('Файл отправлен всем подключённым пользователям.')
    }
    clearSelectedFile()
    draft.value = ''
  } catch (error) {
    addSystemMessage(error.message || 'Файл не удалось отправить.', 'error')
  } finally {
    isUploadingFile.value = false
  }
}

/** Uploads one attachment and its optional caption through the HTTP file API. */
async function uploadFile(file, target, caption) {
  if (!props.fileAccessToken) throw new Error('Токен файловой сессии отсутствует.')

  const form = new FormData()
  form.append('deliveryMode', target.deliveryMode)
  if (target.recipientId) form.append('recipientId', target.recipientId)
  if (target.groupId) form.append('groupId', target.groupId)
  form.append('caption', caption)
  form.append('file', file, file.name)

  const response = await fetch('/api/files', {
    method: 'POST',
    headers: { Authorization: `Bearer ${props.fileAccessToken}` },
    body: form,
  })
  if (!response.ok) throw new Error(await readApiError(response, 'Файл не удалось отправить.'))
  return response.json()
}

/** Extracts the server's JSON message or returns a local fallback. */
async function readApiError(response, fallback) {
  try {
    const payload = await response.json()
    return typeof payload.message === 'string' ? payload.message : fallback
  } catch {
    return fallback
  }
}

/** Validates and stores the file selected through the hidden native picker. */
function handleFileSelection(event) {
  const file = event.target.files?.[0]
  if (!file) return
  if (!file.size) {
    addSystemMessage('Нельзя отправить пустой файл.', 'error')
    clearSelectedFile()
    return
  }
  if (file.size > MAX_FILE_SIZE_BYTES) {
    addSystemMessage('Максимальный размер файла — 25 МиБ.', 'error')
    clearSelectedFile()
    return
  }
  selectedFile.value = file
}

/** Opens the browser's file picker. */
function openFilePicker() {
  fileInput.value?.click()
}

/** Clears the current attachment and resets the native input for reselection. */
function clearSelectedFile() {
  selectedFile.value = null
  if (fileInput.value) fileInput.value.value = ''
}

/** Downloads an attachment with the current session token and saves it locally. */
async function downloadFile(message) {
  if (!props.fileAccessToken || !message.fileId) {
    return addSystemMessage('Для скачивания файла требуется активное подключение.', 'error')
  }

  downloadingFileIds.value.add(message.fileId)
  try {
    const response = await fetch(`/api/files/${encodeURIComponent(message.fileId)}`, {
      headers: { Authorization: `Bearer ${props.fileAccessToken}` },
    })
    if (!response.ok) throw new Error(await readApiError(response, 'Файл не удалось скачать.'))

    const objectUrl = URL.createObjectURL(await response.blob())
    const link = document.createElement('a')
    link.href = objectUrl
    link.download = message.fileName || 'attachment'
    document.body.appendChild(link)
    link.click()
    link.remove()
    setTimeout(() => URL.revokeObjectURL(objectUrl), 1000)
  } catch (error) {
    addSystemMessage(error.message || 'Файл не удалось скачать.', 'error')
  } finally {
    downloadingFileIds.value.delete(message.fileId)
  }
}

/** Formats attachment sizes for compact chat display. */
function formatFileSize(sizeBytes) {
  if (!sizeBytes) return 'Размер неизвестен'
  if (sizeBytes < 1024 * 1024) return `${Math.ceil(sizeBytes / 1024)} КиБ`
  return `${(sizeBytes / (1024 * 1024)).toFixed(1)} МиБ`
}

/** Sends the draft text or selected attachment to all other connected users. */
async function sendToAll() {
  const content = draft.value.trim()
  if (!props.isConnected) return addSystemMessage('Сначала подключитесь к серверу.', 'error')
  if (selectedFile.value) return sendAttachment({ deliveryMode: 'BROADCAST' })
  if (!content) return
  try {
    props.sendCommand('SEND_MESSAGE', {
      recipientId: null,
      deliveryMode: 'BROADCAST',
      contentType: 'TEXT',
      content,
    })
    draft.value = ''
  } catch {
    addSystemMessage('Сообщение не удалось отправить всем.', 'error')
  }
}

/** Sends the draft text or selected attachment to the active group. */
async function sendGroupMessage() {
  const content = draft.value.trim()
  if (!props.isConnected) return addSystemMessage('Сначала подключитесь к серверу.', 'error')
  if (!props.activeGroup || (!content && !selectedFile.value)) return
  if (selectedFile.value) {
    return sendAttachment({ deliveryMode: 'GROUP', groupId: props.activeGroup })
  }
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

/** Sets the direct-message recipient from an online-user selection. */
function setRecipientId(userId) {
  if (isValidUuid(userId)) recipient.value = userId
}

/** Formats a message timestamp for display in the chat. */
function formatTime(date) {
  return new Intl.DateTimeFormat('ru-RU', {
    hour: '2-digit',
    minute: '2-digit',
  }).format(date)
}

defineExpose({ addSystemMessage, addChatMessage, addHistoryPage, clearHistory, setRecipientId, handleMessageSent })
</script>

<template>
  <section class="chat-card" aria-label="Переписка">
    <div v-if="messages.length === 0" class="empty-state">
      <div class="empty-illustration" aria-hidden="true">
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
              <span>{{ message.groupId ? (message.kind === 'outgoing' ? `Вы · ${message.groupName}` : `${message.sender} · ${message.groupName}`) : (message.kind === 'outgoing' ? (message.isBroadcast ? 'Вы · всем' : `Вы → ${message.recipient || message.recipientId || 'получателю'}`) : (message.isBroadcast ? `${message.sender} · всем` : message.sender)) }}</span>
              <time>{{ formatTime(message.time) }}</time>
            </div>
            <p v-if="message.content" class="message-bubble">{{ message.content }}</p>
            <div v-if="message.fileId" class="attachment-bubble">
              <div class="attachment-details">
                <span class="attachment-icon" aria-hidden="true">📎</span>
                <span class="attachment-name">{{ message.fileName }}</span>
                <span class="attachment-size">{{ formatFileSize(message.sizeBytes) }}</span>
              </div>
              <button
                class="attachment-download-button"
                type="button"
                :disabled="downloadingFileIds.has(message.fileId) || !props.fileAccessToken"
                @click="downloadFile(message)"
              >
                {{ downloadingFileIds.has(message.fileId) ? 'Скачиваем…' : 'Скачать' }}
              </button>
            </div>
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

      <input
        ref="fileInput"
        class="file-input-hidden"
        type="file"
        :disabled="!props.isConnected || isUploadingFile"
        @change="handleFileSelection"
      />

      <div v-if="selectedFile" class="selected-file" aria-live="polite">
        <span class="selected-file-name">{{ selectedFile.name }} · {{ formatFileSize(selectedFile.size) }}</span>
        <button type="button" :disabled="isUploadingFile" aria-label="Убрать вложение" @click="clearSelectedFile">×</button>
      </div>

      <div class="composer-row">
        <button
          class="attachment-button"
          type="button"
          :disabled="!props.isConnected || isUploadingFile"
          aria-label="Прикрепить файл к сообщению"
          title="Прикрепить файл к личному сообщению, группе или рассылке (максимум 25 МиБ)"
          @click="openFilePicker"
        >
          <span aria-hidden="true">📎</span>
          <span>Файл</span>
        </button>
        <textarea
          v-model="draft"
          aria-label="Текст сообщения"
          rows="1"
          :disabled="!props.isConnected || isUploadingFile"
          @keydown.enter.exact.prevent="sendMessage"
        />
        <button
          class="group-send-button"
          type="button"
          :disabled="!props.isConnected || !props.activeGroup || (!draft.trim() && !selectedFile) || isUploadingFile"
          :aria-label="props.activeGroup ? `Отправить сообщение в группу ${props.activeGroupName}` : 'Выберите группу для отправки сообщения'"
          :title="'Отправить сообщение или файл в выбранную группу'"
          @click="sendGroupMessage"
        >
          <span class="group-send-label">{{ selectedFile ? 'Файл в группу' : 'В группу' }}</span>
          <span class="group-send-short">{{ selectedFile ? 'Файл' : 'Группа' }}</span>
        </button>
        <button
          class="broadcast-button"
          type="button"
          :disabled="!props.isConnected || (!draft.trim() && !selectedFile) || isUploadingFile"
          aria-label="Отправить сообщение всем пользователям"
          :title="'Отправить сообщение или файл всем подключённым пользователям, кроме себя'"
          @click="sendToAll"
        >
          <span class="broadcast-label">{{ selectedFile ? 'Файл всем' : 'Отправить всем' }}</span>
          <span class="broadcast-short">{{ selectedFile ? 'Файл' : 'Всем' }}</span>
        </button>
        <button class="send-button" type="submit" :disabled="!props.isConnected || !recipient.trim() || (!draft.trim() && !selectedFile) || isUploadingFile" aria-label="Отправить сообщение">
          <span>{{ isUploadingFile ? 'Загружаем…' : selectedFile ? 'Отправить файл' : 'Отправить' }}</span>
          <span class="send-arrow" aria-hidden="true">↗</span>
        </button>
      </div>
    </form>
  </section>
</template>

<style scoped>
.chat-card {
  display: flex;
  min-height: 680px;
  flex-direction: column;
  overflow: hidden;
  border: 1px solid var(--line);
  border-radius: 4px;
  background: var(--surface);
}

.empty-state {
  display: grid;
  flex: 1;
  min-height: 300px;
  place-items: center;
  padding: 24px;
}
.empty-state::after { content: 'Сообщений пока нет'; color: var(--subtle); font-size: 14px; }
.empty-illustration { display: none; }

.message-list {
  display: flex;
  flex: 1;
  min-height: 300px;
  max-height: 480px;
  flex-direction: column;
  gap: 12px;
  overflow-y: auto;
  padding: 16px;
  scrollbar-color: #555 #222;
  scrollbar-width: thin;
}
.message-row { display: flex; max-width: 85%; align-items: flex-end; gap: 8px; }
.message-outgoing { align-self: flex-end; justify-content: flex-end; }
.message-incoming { align-self: flex-start; }
.message-avatar {
  display: grid;
  width: 26px;
  height: 26px;
  flex: 0 0 auto;
  place-items: center;
  border: 1px solid var(--line);
  border-radius: 3px;
  background: #222;
  color: var(--muted);
  font-size: 11px;
}
.message-body { min-width: 0; }
.message-meta { display: flex; align-items: center; gap: 8px; margin: 0 2px 5px; color: var(--muted); font-size: 11px; }
.message-outgoing .message-meta { justify-content: flex-end; }
.message-meta time, .system-message time { color: var(--subtle); font-size: 10px; }
.message-bubble {
  max-width: 100%;
  margin: 0;
  padding: 8px 10px;
  overflow-wrap: anywhere;
  border: 1px solid #353535;
  border-radius: 3px;
  background: #242424;
  color: var(--ink);
  font-size: 14px;
  line-height: 1.45;
  white-space: pre-wrap;
}
.message-outgoing .message-bubble { background: #303030; }

.attachment-bubble {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  margin-top: 6px;
  padding: 8px;
  border: 1px solid var(--line);
  border-radius: 3px;
  background: #1a1a1a;
}
.message-outgoing .attachment-bubble { background: #282828; }
.attachment-details { display: grid; min-width: 0; grid-template-columns: 18px minmax(0, 1fr); align-items: center; gap: 3px 6px; }
.attachment-icon { grid-row: span 2; font-size: 14px; }
.attachment-name, .selected-file-name { overflow-wrap: anywhere; color: var(--ink); font-size: 12px; }
.attachment-size { color: var(--muted); font-size: 11px; }
.attachment-download-button, .attachment-button, .broadcast-button, .group-send-button, .send-button {
  min-height: 36px;
  padding: 6px 10px;
  border: 1px solid #444;
  border-radius: 3px;
  background: #303030;
  color: var(--ink);
  font-size: 12px;
}
.attachment-download-button:hover:not(:disabled), .attachment-button:hover:not(:disabled), .broadcast-button:hover:not(:disabled), .group-send-button:hover:not(:disabled), .send-button:hover:not(:disabled) { background: #3a3a3a; }
.attachment-download-button:disabled, .attachment-button:disabled, .broadcast-button:disabled, .group-send-button:disabled, .send-button:disabled { border-color: #303030; background: #222; color: #777; }

.system-message {
  display: flex;
  max-width: 92%;
  align-items: center;
  align-self: center;
  gap: 7px;
  padding: 6px 9px;
  border: 1px solid var(--line);
  border-radius: 3px;
  background: #202020;
  color: var(--muted);
  font-size: 12px;
  line-height: 1.4;
  text-align: center;
}
.system-message time { flex: 0 0 auto; }
.system-error { border-color: #514040; background: #2a2020; color: #d4aaaa; }

.composer { padding: 12px; border-top: 1px solid var(--line); background: #181818; }
.recipient-field { display: flex; align-items: center; gap: 8px; margin-bottom: 8px; }
.recipient-field > span { color: var(--muted); font-size: 12px; }
.recipient-field input {
  width: 300px;
  max-width: 100%;
  min-height: 32px;
  padding: 5px 8px;
  border: 1px solid var(--line);
  border-radius: 3px;
  background: #111;
  color: var(--ink);
  font-size: 12px;
}
.recipient-field input::placeholder, .composer textarea::placeholder { color: #777; }
.recipient-field input:focus, .composer textarea:focus { border-color: #777; outline: none; }
.recipient-field input:disabled, .composer textarea:disabled { color: #777; background: #1d1d1d; }
.file-input-hidden { display: none; }
.selected-file { display: flex; align-items: center; justify-content: space-between; gap: 10px; margin-bottom: 8px; padding: 7px 8px; border: 1px solid var(--line); border-radius: 3px; background: #222; }
.selected-file button { width: 26px; height: 26px; border: 1px solid var(--line); border-radius: 3px; background: #303030; color: var(--ink); font-size: 16px; }
.composer-row { display: flex; align-items: flex-end; gap: 6px; }
.composer textarea {
  width: 100%;
  min-width: 80px;
  min-height: 36px;
  max-height: 110px;
  flex: 1;
  resize: vertical;
  padding: 8px;
  border: 1px solid var(--line);
  border-radius: 3px;
  background: #111;
  color: var(--ink);
  font-size: 13px;
  line-height: 1.4;
}
.broadcast-short, .group-send-short { display: none; }
.send-button { display: inline-flex; flex: 0 0 auto; align-items: center; gap: 7px; }
.send-arrow { font-size: 14px; }
.composer-hint { margin: 7px 0 0; color: var(--subtle); font-size: 11px; }

@media (max-width: 900px) {
  .chat-card { min-height: 560px; }
  .composer-row { flex-wrap: wrap; }
  .composer textarea { order: -1; flex: 1 0 100%; }
}

@media (max-width: 520px) {
  .chat-card { min-height: 520px; }
  .message-list { padding: 10px; }
  .message-row { max-width: 95%; }
  .recipient-field { align-items: flex-start; flex-direction: column; gap: 4px; }
  .recipient-field input { width: 100%; }
  .broadcast-label, .group-send-label { display: none; }
  .broadcast-short, .group-send-short { display: inline; }
}
</style>
