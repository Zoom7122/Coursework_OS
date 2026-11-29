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
    kind: message.kind,
    sender: message.sender || 'Неизвестный пользователь',
    recipient: message.recipient,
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
    isUploadingFile.value = true
    try {
      const uploaded = await uploadFile(file, cleanRecipient, content)
      addChatMessage({
        kind: 'outgoing',
        messageId: uploaded.fileId,
        fileId: uploaded.fileId,
        fileName: uploaded.fileName || file.name,
        sizeBytes: uploaded.sizeBytes ?? file.size,
        contentType: uploaded.contentType || file.type || 'application/octet-stream',
        sender: props.username.trim(),
        recipient: cleanRecipient,
        content: uploaded.caption || '',
        sentAt: uploaded.sentAt,
      })
      clearSelectedFile()
      draft.value = ''
    } catch (error) {
      addSystemMessage(error.message || 'Файл не удалось отправить.', 'error')
    } finally {
      isUploadingFile.value = false
    }
    return
  }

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

/** Uploads one attachment and its optional caption through the HTTP file API. */
async function uploadFile(file, recipientId, caption) {
  if (!props.fileAccessToken) throw new Error('Токен файловой сессии отсутствует.')

  const form = new FormData()
  form.append('recipientId', recipientId)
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
          aria-label="Прикрепить файл к личному сообщению"
          title="Прикрепить файл к личному сообщению (максимум 25 МиБ)"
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
          :disabled="!props.isConnected || !props.activeGroup || !draft.trim() || selectedFile || isUploadingFile"
          :aria-label="props.activeGroup ? `Отправить сообщение в группу ${props.activeGroupName}` : 'Выберите группу для отправки сообщения'"
          :title="selectedFile ? 'Файлы можно отправлять только в личном чате' : 'Отправить сообщение в выбранную группу'"
          @click="sendGroupMessage"
        >
          <span class="group-send-label">В группу</span>
          <span class="group-send-short">Группа</span>
        </button>
        <button
          class="broadcast-button"
          type="button"
          :disabled="!props.isConnected || !draft.trim() || selectedFile || isUploadingFile"
          aria-label="Отправить сообщение всем пользователям"
          :title="selectedFile ? 'Файлы можно отправлять только в личном чате' : 'Отправить сообщение всем подключённым пользователям'"
          @click="sendToAll"
        >
          <span class="broadcast-label">Отправить всем</span>
          <span class="broadcast-short">Всем</span>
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

.attachment-bubble { display: grid; grid-template-columns: minmax(0, 1fr) auto; align-items: center; gap: 12px; margin-top: 8px; padding: 10px 12px; border: 1px solid rgba(255, 255, 255, 0.06); border-radius: 12px; background: #171b23; }

.message-outgoing .attachment-bubble { background: #292640; }

.attachment-details { display: grid; min-width: 0; grid-template-columns: 18px minmax(0, 1fr); align-items: center; gap: 3px 7px; }

.attachment-icon { grid-row: span 2; font-size: 15px; }

.attachment-name, .selected-file-name { overflow-wrap: anywhere; color: #e1e3eb; font-size: 10px; font-weight: 650; }

.attachment-size { color: #838c9a; font-size: 9px; }

.attachment-download-button { min-height: 32px; padding: 0 10px; border: 0; border-radius: 8px; background: #383351; color: #dedaff; font-size: 9px; font-weight: 700; }

.attachment-download-button:hover:not(:disabled) { background: #494263; }

.attachment-download-button:disabled { cursor: wait; opacity: 0.65; }

.system-message { display: flex; align-items: center; gap: 7px; align-self: center; max-width: 92%; padding: 7px 11px; border-radius: 20px; background: #181b21; color: #858e9b; font-size: 9px; line-height: 1.45; text-align: center; }

.system-message time { flex: 0 0 auto; }

.system-error { background: #2b1b20; color: #ed9ca2; }

.composer { padding: 15px 22px 17px; background: #14171d; box-shadow: 0 -1px 0 rgba(255, 255, 255, 0.045); }

.recipient-field { display: flex; align-items: center; gap: 9px; margin-bottom: 10px; }

.recipient-field > span { color: #818a98; font-size: 10px; font-weight: 700; }

.recipient-field input { width: 300px; max-width: 100%; height: 31px; padding: 0 10px; border-radius: 9px; font-size: 11px; }

.recipient-field input:disabled { color: #69727e; background: #171a20; }

.composer-row { display: flex; align-items: flex-end; gap: 9px; }

.file-input-hidden { display: none; }

.selected-file { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin: 0 0 10px; padding: 8px 11px; border: 1px solid rgba(139, 124, 255, 0.18); border-radius: 9px; background: rgba(139, 124, 255, 0.07); }

.selected-file button { flex: 0 0 auto; width: 24px; height: 24px; border: 0; border-radius: 7px; background: #2a2737; color: #c9c2ff; font-size: 16px; line-height: 1; }

.attachment-button { display: inline-flex; flex: 0 0 auto; align-items: center; justify-content: center; gap: 6px; height: 41px; padding: 0 12px; border: 0; border-radius: 10px; background: #20232d; color: #b8b2e3; font-size: 10px; font-weight: 700; }

.attachment-button:hover:not(:disabled) { background: #2a293c; color: #efedff; }

.attachment-button:disabled { background: #1a1d23; color: #646d79; }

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
