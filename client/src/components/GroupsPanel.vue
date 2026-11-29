<script setup>
import { computed, reactive, ref } from 'vue'
import { isValidUuid } from '../utils/uuid.js'

const props = defineProps({
  isConnected: { type: Boolean, required: true },
  historyLoading: { type: Boolean, required: true },
  historyHasMore: { type: Boolean, required: true },
  sendCommand: { type: Function, required: true },
})

const emit = defineEmits([
  'system-message',
  'load-direct-history',
  'load-group-history',
  'load-older-history',
])

const groups = defineModel('groups', { type: Array, required: true })
const activeGroup = defineModel('activeGroup', { type: String, required: true })
const groupNameInput = ref('')
const isPrivateGroup = ref(false)
const createGroupPassword = ref('')
const groupSearchName = ref('')
const groupSearchOffset = ref(0)
const groupSearchResults = ref([])
const historyPeerUsername = ref('')
const isGroupWindowOpen = ref(false)
const selectedJoinGroup = ref(null)
const joinGroupPassword = ref('')
const groupWindowError = ref('')
const pendingGroupJoinRequests = reactive(new Map())
const pendingGroupIds = computed(() => [...pendingGroupJoinRequests.values()])

/** Emits a chat status from a group action. */
function showSystemMessage(content, kind = 'system') {
  emit('system-message', content, kind)
}

/** Creates a public or private group using the group form values. */
function createGroup() {
  const groupName = groupNameInput.value.trim()
  if (!props.isConnected) {
    showSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }
  if (!groupName) {
    showSystemMessage('Укажите имя группы.', 'error')
    return
  }
  if (isPrivateGroup.value && !createGroupPassword.value) {
    showSystemMessage('Для приватной группы укажите пароль.', 'error')
    return
  }
  try {
    props.sendCommand('CREATE_GROUP', {
      groupName,
      isPrivate: isPrivateGroup.value,
      password: isPrivateGroup.value ? createGroupPassword.value : null,
    })
    groupNameInput.value = ''
    createGroupPassword.value = ''
    isPrivateGroup.value = false
  } catch {
    showSystemMessage('Группу не удалось создать.', 'error')
  }
}

/** Opens a password prompt for private groups or joins an open group. */
function selectGroupToJoin(group) {
  groupWindowError.value = ''
  selectedJoinGroup.value = group.isPrivate ? group : null
  joinGroupPassword.value = ''
  if (!group.isPrivate) sendGroupJoin(group, null)
}

/** Validates and submits the password for the selected private group. */
function joinSelectedGroup() {
  const group = selectedJoinGroup.value
  if (!group) return
  if (!joinGroupPassword.value) {
    groupWindowError.value = 'Для приватной группы укажите пароль.'
    return
  }
  sendGroupJoin(group, joinGroupPassword.value)
}

/** Clears the selected private group and its password prompt. */
function cancelGroupSelection() {
  selectedJoinGroup.value = null
  joinGroupPassword.value = ''
  groupWindowError.value = ''
}

/** Sends JOIN_GROUP and tracks its request until the server responds. */
function sendGroupJoin(group, groupPassword) {
  if (!props.isConnected) {
    showSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }
  try {
    groupWindowError.value = ''
    const requestId = props.sendCommand('JOIN_GROUP', {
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
  if (!activeGroup.value || !props.isConnected) return
  try {
    props.sendCommand('LEAVE_GROUP', { groupId: activeGroup.value })
  } catch {
    showSystemMessage('Не удалось выйти из группы.', 'error')
  }
}

/** Closes group search and clears any password entered for a private group. */
function closeGroupWindow() {
  isGroupWindowOpen.value = false
  cancelGroupSelection()
}

/** Sends FIND_GROUPS with its optional name and required integer offset. */
function findGroups() {
  const rawOffset = groupSearchOffset.value
  const offset = Number(rawOffset)
  if (!props.isConnected) {
    showSystemMessage('Сначала подключитесь к серверу.', 'error')
    return
  }
  if (String(rawOffset).trim() === '' || !Number.isInteger(offset) || offset < 0 || offset > 2_147_483_647) {
    showSystemMessage('Смещение должно быть целым неотрицательным числом.', 'error')
    return
  }
  try {
    closeGroupWindow()
    props.sendCommand('FIND_GROUPS', { name: groupSearchName.value.trim(), offset })
  } catch {
    showSystemMessage('Не удалось отправить запрос на поиск групп.', 'error')
  }
}

/** Looks up display details for a group in either known or found groups. */
function findGroupSummary(groupId) {
  return groups.value.find(group => group.groupId === groupId)
    || groupSearchResults.value.find(group => group.groupId === groupId)
}

/** Adds or updates the summary of a group joined by the current user. */
function rememberGroup(group) {
  const index = groups.value.findIndex(existing => existing.groupId === group.groupId)
  if (index === -1) groups.value.push(group)
  else groups.value[index] = group
}

/** Applies group command responses and search results from the server. */
function handleProtocolMessage(type, payload, requestId) {
  if (type === 'GROUPS_FOUND') {
    groupSearchResults.value = (Array.isArray(payload.groups) ? payload.groups : []).filter(group =>
      group && isValidUuid(group.groupId) && typeof group.groupName === 'string' && typeof group.isPrivate === 'boolean',
    )
    isGroupWindowOpen.value = true
    cancelGroupSelection()
    return
  }
  if (type === 'GROUP_CREATED' || type === 'GROUP_JOINED') {
    handleGroupJoined(type, payload, requestId)
    return
  }
  if (type === 'GROUP_LEFT') handleGroupLeft(payload)
}

/** Updates membership state after the server confirms a group join or create. */
function handleGroupJoined(type, payload, requestId) {
  if (requestId) pendingGroupJoinRequests.delete(requestId)
  if (!isValidUuid(payload.groupId)) return
  const knownGroup = findGroupSummary(payload.groupId)
  const group = {
    groupId: payload.groupId,
    groupName: payload.groupName || knownGroup?.groupName || 'Без названия',
    isPrivate: typeof payload.isPrivate === 'boolean' ? payload.isPrivate : knownGroup?.isPrivate === true,
  }
  rememberGroup(group)
  activeGroup.value = group.groupId
  showSystemMessage(type === 'GROUP_CREATED'
    ? `Группа «${group.groupName}» создана.`
    : `Вы вступили в группу «${group.groupName}».`)
  if (type === 'GROUP_JOINED') closeGroupWindow()
}

/** Removes a group after the server confirms that the user left it. */
function handleGroupLeft(payload) {
  const groupName = findGroupSummary(payload.groupId)?.groupName || 'группе'
  groups.value = groups.value.filter(group => group.groupId !== payload.groupId)
  if (activeGroup.value === payload.groupId) activeGroup.value = groups.value[0]?.groupId || ''
  showSystemMessage(`Вы вышли из группы «${groupName}».`)
}

/** Shows a correlated join error in the group picker and clears the password. */
function handleProtocolError(requestId, message) {
  if (!requestId || !pendingGroupJoinRequests.has(requestId)) return
  pendingGroupJoinRequests.delete(requestId)
  joinGroupPassword.value = ''
  if (isGroupWindowOpen.value) groupWindowError.value = message || 'Не удалось вступить в группу.'
}

/** Clears the group panel's local form and membership state for a new session. */
function resetSession() {
  groups.value = []
  activeGroup.value = ''
  groupSearchResults.value = []
  pendingGroupJoinRequests.clear()
  closeGroupWindow()
}

/** Starts a direct history request for the peer name entered in this panel. */
function loadDirectHistory() {
  emit('load-direct-history', historyPeerUsername.value.trim())
}

defineExpose({ handleProtocolMessage, handleProtocolError, resetSession })
</script>

<template>
  <details class="group-window" >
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
        :disabled="!props.isConnected"
      />
      <label class="checkbox-field">
        <input v-model="isPrivateGroup" type="checkbox" :disabled="!props.isConnected" />
        Приватная группа
      </label>
      <input
        v-if="isPrivateGroup"
        v-model="createGroupPassword"
        type="password"
        autocomplete="new-password"
        placeholder="Пароль группы"
        aria-label="Пароль новой группы"
        :disabled="!props.isConnected"
      />
      <button type="button" :disabled="!props.isConnected || !groupNameInput.trim() || (isPrivateGroup && !createGroupPassword)" @click="createGroup">Создать группу</button>

      <label for="group-search-name">Имя для поиска</label>
      <input
        id="group-search-name"
        v-model="groupSearchName"
        autocomplete="off"
        placeholder="Пустое имя — все группы"
        :disabled="!props.isConnected"
      />
      <label for="group-search-offset">Offset</label>
      <input
        id="group-search-offset"
        v-model.number="groupSearchOffset"
        type="number"
        min="0"
        step="1"
        :disabled="!props.isConnected"
      />
      <button type="button" :disabled="!props.isConnected" @click="findGroups">Найти группы</button>

      <label for="active-group">Активная группа</label>
      <select id="active-group" v-model="activeGroup" :disabled="!props.isConnected || groups.length === 0">
        <option value="">Выберите группу</option>
        <option v-for="group in groups" :key="group.groupId" :value="group.groupId">
          {{ group.groupName }} · {{ group.isPrivate ? 'приватная' : 'открытая' }}
        </option>
      </select>
      <div class="group-actions">
        <button type="button" :disabled="!props.isConnected || !activeGroup" @click="leaveActiveGroup">Выйти из группы</button>
      </div>

      <div class="history-tools" aria-label="Загрузка истории">
        <div class="group-tools-heading">ИСТОРИЯ ПЕРЕПИСКИ</div>
        <label for="history-peer-username">История с собеседником</label>
        <input
          id="history-peer-username"
          v-model="historyPeerUsername"
          autocomplete="off"
          placeholder="Имя пользователя"
          :disabled="!props.isConnected"
        />
        <button type="button" :disabled="!props.isConnected || !historyPeerUsername.trim() || props.historyLoading" @click="loadDirectHistory">Загрузить историю переписки</button>
        <button type="button" :disabled="!props.isConnected || !activeGroup || props.historyLoading" @click="emit('load-group-history')">Загрузить историю группы</button>
        <button v-if="props.historyHasMore" type="button" :disabled="!props.isConnected || props.historyLoading" @click="emit('load-older-history')">
          {{ props.historyLoading ? 'Загружаем…' : 'Загрузить более ранние сообщения' }}
        </button>
      </div>
    </section>
  </details>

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
          <button
            type="button"
            :disabled="pendingGroupIds.includes(group.groupId)"
            @click="selectGroupToJoin(group)"
          >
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
          <button type="submit" :disabled="!joinGroupPassword || pendingGroupIds.includes(selectedJoinGroup.groupId)">Вступить в группу</button>
          <button type="button" @click="cancelGroupSelection">Отмена</button>
        </div>
      </form>

      <p v-if="groupWindowError" class="group-modal-error" role="alert">{{ groupWindowError }}</p>
    </section>
  </div>
</template>

<style scoped>
.group-tools input::placeholder, .private-join-form input::placeholder { color: #596271; }

.group-tools input:focus, .group-tools select:focus, .private-join-form input:focus { background: #141821; box-shadow: 0 0 0 3px rgba(139, 124, 255, 0.14); }

.group-window {margin-top: 5%; margin-left: 30%; position: sticky; flex: 0 0 auto; }

.group-window > summary { display: inline-flex; min-height: 39px; align-items: center; justify-content: center; gap: 8px; padding: 0 13px; border: 0; border-radius: 11px; background: #191b25; color: #c6c1f7; cursor: pointer; font-size: 11px; font-weight: 700; list-style: none; transition: background 0.18s, color 0.18s, transform 0.18s; }

.group-window > summary::-webkit-details-marker { display: none; }

.group-window > summary:hover { background: #242333; color: #e5e1ff; transform: translateY(-1px); }

.group-window-icon { color: var(--accent-bright); font-size: 15px; line-height: 1; }

.group-window[open]::before { position: fixed; z-index: 39; inset: 0; background: rgba(4, 6, 10, 0.78); backdrop-filter: blur(9px); content: ''; }

.group-window[open] > summary { position: fixed; z-index: 45; top: max(16px, calc((100vh - 620px) / 2)); right: max(16px, calc((100vw - 560px) / 2)); width: 40px; height: 40px; min-height: 40px; padding: 0; border-radius: 50%; background: #272331; color: #d7d2fa; font-size: 0; }

.group-window[open] > summary .group-window-icon, .group-window[open] > summary .group-window-label { display: none; }

.group-window[open] > summary::after { content: '×'; font-size: 25px; font-weight: 400; line-height: 1; }

.group-tools { position: fixed; z-index: 44; top: 50%; left: 50%; display: flex; width: min(560px, calc(100vw - 32px)); max-height: calc(100vh - 32px); flex-direction: column; gap: 11px; overflow-y: auto; padding: 27px; border: 1px solid rgba(255, 255, 255, 0.07); border-radius: 24px; background: linear-gradient(155deg, #1a1d25, #12151b 75%); box-shadow: 0 32px 100px rgba(0, 0, 0, 0.58); transform: translate(-50%, -50%); scrollbar-color: #343746 transparent; scrollbar-width: thin; }

.group-window-heading { display: flex; align-items: flex-end; justify-content: space-between; gap: 18px; margin: 0 0 7px; padding: 0 0 14px; box-shadow: 0 1px 0 rgba(255, 255, 255, 0.055); }

.group-window-heading h2 { margin: 5px 0 0; color: #f0eff8; font: 800 21px 'Manrope', sans-serif; letter-spacing: -0.6px; }

.group-window-heading p { max-width: 230px; margin: 0; color: #7f8795; font-size: 10px; line-height: 1.55; text-align: right; }

.group-tools-heading { margin: 5px 0 0; color: #777f8d; font-size: 9px; font-weight: 800; letter-spacing: 1.3px; }

.group-tools label { margin: 0 0 -3px; color: #aeb4bf; font-size: 11px; font-weight: 700; }

.group-tools input, .group-tools select { width: 100%; min-height: 38px; padding: 0 12px; border: 1px solid transparent; border-radius: 10px; outline: none; background: #101319; color: #e5e7ed; font-size: 11px; box-shadow: inset 0 1px 5px rgba(0, 0, 0, 0.2); transition: background 0.18s, box-shadow 0.18s; }

.group-tools input[type="checkbox"] { width: 16px; min-height: 16px; flex: 0 0 auto; margin: 0; padding: 0; accent-color: var(--accent); box-shadow: none; }

.group-tools .checkbox-field { display: flex; align-items: center; gap: 9px; margin: 3px 0; color: #a5adba; font-size: 11px; font-weight: 600; }

.group-tools select:disabled, .group-tools input:disabled { color: #646d79; background: #15181e; }

.group-tools > button, .history-tools > button { min-height: 37px; padding: 0 12px; border: 0; border-radius: 10px; background: #20232d; color: #c3bcff; font-size: 10px; font-weight: 750; transition: background 0.18s, color 0.18s, transform 0.18s; }

.group-tools > button:hover:not(:disabled), .history-tools > button:hover:not(:disabled) { background: #2a293c; color: #eeeaff; transform: translateY(-1px); }

.group-tools > button:disabled, .history-tools > button:disabled { color: #656d7a; background: #191c23; }

.group-actions { display: grid; grid-template-columns: minmax(0, 1fr); gap: 6px; margin: 0 0 2px; }

.group-actions button { min-width: 0; min-height: 34px; padding: 0 10px; border: 0; border-radius: 9px; background: #24191f; color: #e8949c; font-size: 10px; font-weight: 700; }

.group-actions button:hover:not(:disabled) { background: #312027; }

.group-actions button:disabled { color: #655c63; background: #1a181d; }

.history-tools { display: flex; flex-direction: column; gap: 9px; margin-top: 5px; padding-top: 15px; box-shadow: 0 -1px 0 rgba(255, 255, 255, 0.055); }

.history-tools .group-tools-heading { margin-bottom: 2px; }

.history-tools .field-hint { margin: 0; }

.group-modal-backdrop { position: fixed; z-index: 70; inset: 0; display: grid; place-items: center; padding: 20px; background: rgba(4, 6, 10, 0.82); backdrop-filter: blur(8px); }

.group-modal { display: flex; width: min(500px, 100%); max-height: min(620px, calc(100vh - 40px)); flex-direction: column; gap: 15px; overflow-y: auto; padding: 23px; border: 1px solid rgba(255, 255, 255, 0.07); border-radius: 21px; background: linear-gradient(150deg, #1c2028, #13161c); box-shadow: 0 30px 100px rgba(0, 0, 0, 0.6); }

.group-modal-header { display: flex; align-items: flex-start; justify-content: space-between; gap: 14px; }

.group-modal-header h2 { margin: 5px 0 0; color: #f0eff8; font: 800 19px 'Manrope', sans-serif; letter-spacing: -0.5px; }

.group-modal-close { display: grid; flex: 0 0 auto; width: 34px; height: 34px; place-items: center; border: 0; border-radius: 50%; background: #292c35; color: #aeb4c0; font-size: 21px; line-height: 1; }

.group-modal-close:hover { background: #373347; color: #e0dcff; }

.group-modal-list { display: flex; flex-direction: column; gap: 8px; max-height: min(360px, 45vh); overflow-y: auto; padding-right: 2px; }

.group-modal-row { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 12px; border-radius: 12px; background: #151920; }

.group-modal-details { display: flex; min-width: 0; flex-direction: column; gap: 6px; }

.group-modal-details strong { overflow-wrap: anywhere; color: #e0e2e9; font-size: 12px; }

.group-privacy-badge { align-self: flex-start; padding: 4px 8px; border-radius: 20px; background: rgba(84, 214, 162, 0.09); color: #72c9a7; font-size: 9px; font-weight: 700; }

.group-privacy-badge.private { background: rgba(240, 183, 99, 0.1); color: #e2b875; }

.group-modal-row button, .private-join-actions button { min-height: 35px; padding: 0 12px; border: 0; border-radius: 9px; background: #29263d; color: #c9c1ff; font-size: 10px; font-weight: 750; }

.group-modal-row button:hover:not(:disabled), .private-join-actions button:hover:not(:disabled) { background: #393352; color: #f0edff; }

.group-modal-row button:disabled, .private-join-actions button:disabled { cursor: wait; color: #666d7a; background: #20232a; }

.group-modal-empty { margin: 4px 0; padding: 24px 14px; border-radius: 12px; background: #151920; color: #89919f; font-size: 12px; text-align: center; }

.private-join-form { display: flex; flex-direction: column; gap: 9px; padding-top: 15px; box-shadow: 0 -1px 0 rgba(255, 255, 255, 0.055); }

.private-join-form label { color: #aeb4bf; font-size: 11px; font-weight: 700; }

.private-join-form input { width: 100%; height: 39px; padding: 0 12px; border: 1px solid transparent; border-radius: 10px; outline: none; background: #101319; color: #e7e9ef; font-size: 12px; }

.private-join-actions { display: flex; flex-wrap: wrap; gap: 8px; }

.private-join-actions button:first-child { background: linear-gradient(110deg, #897aff, #7061e6); color: #fff; }

.private-join-actions button:first-child:hover:not(:disabled) { filter: brightness(1.1); }

.private-join-actions button:first-child:disabled { background: #393b49; color: #85899a; }

.group-modal-error { margin: 0; padding: 10px 12px; border-radius: 10px; background: #2b1b20; color: #ef9da3; font-size: 11px; line-height: 1.5; }
</style>
