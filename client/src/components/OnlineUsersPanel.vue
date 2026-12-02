<script setup>
import { ref, watch } from 'vue'
import { isValidUuid } from '../utils/uuid.js'

const props = defineProps({
  isConnected: { type: Boolean, required: true },
  sendCommand: { type: Function, required: true },
})

const emit = defineEmits(['select-user'])
const users = ref([])
const nameFilter = ref('')
const isLoading = ref(false)
const error = ref('')
let pendingRequestId = null

/** Requests online users at an offset using the optional username substring. */
function requestOnlineUsers() {
  if (!props.isConnected || isLoading.value) return
  error.value = ''
  isLoading.value = true
  try {
    const name = nameFilter.value.trim()
    pendingRequestId = props.sendCommand('GET_ONLINE_USERS', {
      offset: 0,
      fields: name ? { name } : null,
    })
  } catch {
    pendingRequestId = null
    isLoading.value = false
    error.value = 'Не удалось запросить список.'
  }
}

/** Applies the response that matches the active online-user request. */
function handleProtocolMessage(type, payload, requestId) {
  if (type !== 'ONLINE_USERS_FOUND' || requestId !== pendingRequestId) return
  const entries = Array.isArray(payload.users) ? payload.users : []
  users.value = entries.filter(user => isValidUuid(user?.userId)
    && typeof user.username === 'string' && user.username.trim())
    .map(user => ({ userId: user.userId, username: user.username.trim() }))
  pendingRequestId = null
  isLoading.value = false
  error.value = ''
}

/** Displays an error only when it belongs to the pending user-list request. */
function handleProtocolError(requestId, message) {
  if (!pendingRequestId || requestId !== pendingRequestId) return
  pendingRequestId = null
  isLoading.value = false
  error.value = message || 'Список пользователей не удалось загрузить.'
}

/** Clears users and pending request state when the session ends. */
function resetSession() {
  users.value = []
  pendingRequestId = null
  isLoading.value = false
  error.value = ''
}

/** Loads users after login and clears stale results after disconnect. */
watch(() => props.isConnected, connected => {
  if (connected) requestOnlineUsers()
  else resetSession()
})

defineExpose({ handleProtocolMessage, handleProtocolError, resetSession })
</script>

<template>
  <section class="online-users-panel" aria-label="Пользователи онлайн">
    <div class="online-users-heading">
      <h2>Сейчас онлайн</h2>
      <button type="button" :disabled="!props.isConnected || isLoading" @click="requestOnlineUsers">
        {{ isLoading ? 'Загрузка…' : 'Обновить' }}
      </button>
    </div>

    <form class="online-users-search" @submit.prevent="requestOnlineUsers">
      <input
        v-model="nameFilter"
        type="search"
        autocomplete="off"
        placeholder="Поиск по имени"
        :disabled="!props.isConnected || isLoading"
      />
      <button type="submit" :disabled="!props.isConnected || isLoading">Найти</button>
    </form>

    <p v-if="error" class="online-users-status online-users-error" role="status">{{ error }}</p>
    <p v-else-if="!props.isConnected" class="online-users-status">Подключитесь к серверу.</p>
    <p v-else-if="isLoading" class="online-users-status">Получаем список…</p>
    <p v-else-if="users.length === 0" class="online-users-status">Кроме вас, никого нет.</p>

    <ul v-if="users.length" class="online-users-list">
      <li v-for="user in users" :key="user.userId">
        <button type="button" class="online-user" @click="emit('select-user', user.userId)">
          <span>{{ user.username }}</span>
          <small>{{ user.userId }}</small>
        </button>
      </li>
    </ul>
  </section>
</template>

<style scoped>
.online-users-panel {
  min-width: 0;
  padding: 12px;
  border: 1px solid var(--line);
  border-radius: 4px;
  background: var(--surface);
  color: var(--ink);
}

.online-users-heading {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.online-users-heading h2 {
  margin: 0;
  font-size: 15px;
  font-weight: 600;
}

.online-users-heading button,
.online-user,
.online-users-search input,
.online-users-search button {
  border: 1px solid var(--line);
  border-radius: 3px;
  background: var(--surface-raised);
  color: var(--ink);
}

.online-users-heading button {
  padding: 5px 8px;
  font-size: 12px;
}

.online-users-search {
  display: flex;
  gap: 5px;
  margin-top: 9px;
}

.online-users-search input {
  width: 100%;
  min-width: 0;
  padding: 6px 7px;
  font-size: 12px;
}

.online-users-search button {
  padding: 5px 8px;
  font-size: 12px;
}

.online-users-heading button:disabled {
  color: var(--subtle);
}

.online-users-status {
  margin: 10px 0 0;
  color: var(--muted);
  font-size: 12px;
}

.online-users-error {
  color: var(--danger);
}

.online-users-list {
  display: grid;
  gap: 5px;
  margin: 10px 0 0;
  padding: 0;
  list-style: none;
}

.online-user {
  display: grid;
  width: 100%;
  gap: 3px;
  padding: 7px;
  text-align: left;
}

.online-user:hover {
  background: var(--surface-soft);
}

.online-user small {
  overflow-wrap: anywhere;
  color: var(--subtle);
  font-size: 10px;
}
</style>
