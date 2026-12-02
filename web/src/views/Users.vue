<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { useI18n } from 'vue-i18n'
import { Plus, Refresh, Edit, Delete, Key, User, Search, UserFilled, Setting, WarningFilled } from '@element-plus/icons-vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { userApi } from '@/api/user'
import type { User as UserType, UserStats } from '@/types'
import { formatSize, formatDate, isValidEmail } from '@/utils/format'
import { useDrawerSize } from '@/utils/useIsMobile'

const { t } = useI18n()
const loading = ref(false)
// 加载失败标志：空态文案"创建第一个用户"只在成功且为空时出现，
// 失败时显示错误态（否则误导用户去创建）
const loadFailed = ref(false)
const users = ref<UserType[]>([])
const totalCount = ref(0)
const currentPage = ref(1)
const pageSize = ref(20)
const searchTerm = ref('')
// 全站统计：服务端聚合，与当前分页页解耦。2026-10-21 审计前这里对
// 当前页 20 条求和冒充总量，用户数超过一页时三张卡随翻页跳动
const stats = ref<UserStats>({ totalUsers: 0, adminCount: 0, enabledCount: 0, totalUsedBytes: 0 })

// 对话框状态
const createDialogVisible = ref(false)
const editDialogVisible = ref(false)
const resetPasswordDialogVisible = ref(false)
const creating = ref(false)
const updating = ref(false)
// 模态统一右侧抽屉：窄屏全宽，宽屏 clamp 随视口连续缩放
const drawerSize = useDrawerSize()

// 表单数据
const newUser = ref({
  username: '',
  password: '',
  confirmPassword: '',
  displayName: '',
  email: '',
  role: 'User',
  quotaGB: 0 as number | null
})

const editUser = ref<UserType | null>(null)
const editForm = ref({
  displayName: '',
  email: '',
  role: '',
  isEnabled: true,
  quotaGB: 0 as number | null
})

const resetPasswordForm = ref({
  userId: '',
  username: '',
  newPassword: '',
  confirmPassword: ''
})

// 角色色走语义变量。2026-10-21 设计审计：原 #409eff/#e6a23c/#f56c6c 是
// Element Plus 默认色板，与 mac 主色阶梯无关；且白字叠 #e6a23c 实测对比度
// 约 2.1:1，亮暗两模都低于图形文本 3:1 下限。语义变量亮暗各自定义
const roles = [
  { value: 'User', label: () => t('users.roles.user'), desc: () => t('users.roleDesc.user'), color: 'var(--el-color-primary)' },
  { value: 'Admin', label: () => t('users.roles.admin'), desc: () => t('users.roleDesc.admin'), color: 'var(--el-color-warning)' },
  { value: 'SuperAdmin', label: () => t('users.roles.superAdmin'), desc: () => t('users.roleDesc.superAdmin'), color: 'var(--el-color-danger)' }
]

const getRoleInfo = (role: string) => {
  const r = roles.find(item => item.value === role)
  return r ? { value: role, label: r.label(), desc: r.desc(), color: r.color } : { value: role, label: role, desc: '', color: 'var(--el-text-color-placeholder)' }
}

const getRoleTagType = (role: string): 'danger' | 'warning' | 'info' | 'success' | 'primary' => {
  switch (role) {
    case 'SuperAdmin': return 'danger'
    case 'Admin': return 'warning'
    default: return 'primary'
  }
}

// 统计数据（全站口径，来自 GET /users/stats）
const loadStats = async () => {
  try {
    const response = await userApi.getUserStats()
    if (response.success && response.data) {
      stats.value = response.data
    }
  } catch {
    // 统计卡失败不阻断列表：卡片留 0，列表照常展示（拦截器已弹错）
  }
}

const loadData = async () => {
  loading.value = true
  loadFailed.value = false
  try {
    const response = await userApi.getUsers({
      page: currentPage.value,
      pageSize: pageSize.value,
      searchTerm: searchTerm.value || undefined
    })
    if (response.success && response.data) {
      users.value = response.data.items
      totalCount.value = response.data.totalCount
    } else {
      loadFailed.value = true
    }
  } catch (error) {
    // 失败与"真的没有用户"是两种处境：空态文案会误导用户去创建，
    // 错误态 + 重试才如实（页头刷新按钮是重试入口）
    loadFailed.value = true
    ElMessage.error(t('common.failed'))
  } finally {
    loading.value = false
  }
}

const handleSearch = () => {
  currentPage.value = 1
  loadData()
}

const openCreateDialog = () => {
  newUser.value = { username: '', password: '', confirmPassword: '', displayName: '', email: '', role: 'User', quotaGB: 0 }
  createDialogVisible.value = true
}

const handleCreateUser = async () => {
  if (!newUser.value.username.trim()) { ElMessage.warning(t('users.usernameRequired')); return }
  if (!newUser.value.password) { ElMessage.warning(t('users.passwordRequired')); return }
  if (newUser.value.password.length < 6) { ElMessage.warning(t('users.passwordMinLength')); return }
  if (newUser.value.password !== newUser.value.confirmPassword) { ElMessage.warning(t('users.passwordMismatch')); return }
  // 邮箱格式：后端只查重不校验格式，非法值会原样落库
  if (newUser.value.email.trim() && !isValidEmail(newUser.value.email)) { ElMessage.warning(t('settings.emailInvalid')); return }

  creating.value = true
  try {
    const quotaGB = newUser.value.quotaGB
    const quotaBytes = quotaGB != null && quotaGB > 0 ? quotaGB * 1024 * 1024 * 1024 : undefined
    const response = await userApi.createUser({
      username: newUser.value.username.trim(),
      password: newUser.value.password,
      displayName: newUser.value.displayName.trim() || undefined,
      email: newUser.value.email.trim() || undefined,
      role: newUser.value.role,
      quotaBytes
    })
    
    if (response.success) {
      ElMessage.success(t('users.createSuccess'))
      createDialogVisible.value = false
      await Promise.all([loadData(), loadStats()])
    } else {
      ElMessage.error(response.error?.message || t('common.failed'))
    }
  } catch (error) {
    ElMessage.error(t('common.failed'))
  } finally {
    creating.value = false
  }
}

const openEditDialog = (user: UserType) => {
  editUser.value = user
  editForm.value = {
    displayName: user.displayName || '',
    email: user.email || '',
    role: user.role,
    isEnabled: user.isEnabled,
    quotaGB: user.quotaBytes ? Math.round(user.quotaBytes / 1024 / 1024 / 1024) : 0
  }
  editDialogVisible.value = true
}

const handleUpdateUser = async () => {
  if (!editUser.value) return
  // 邮箱格式：与创建侧同款校验（后端无格式校验）
  if (editForm.value.email.trim() && !isValidEmail(editForm.value.email)) { ElMessage.warning(t('settings.emailInvalid')); return }

  updating.value = true
  try {
    const quotaGB = editForm.value.quotaGB
    const quotaBytes = quotaGB != null && quotaGB > 0 ? quotaGB * 1024 * 1024 * 1024 : 0
    const response = await userApi.updateUser(editUser.value.id, {
      displayName: editForm.value.displayName.trim() || undefined,
      email: editForm.value.email.trim() || undefined,
      role: editForm.value.role,
      isEnabled: editForm.value.isEnabled,
      quotaBytes
    })
    
    if (response.success) {
      ElMessage.success(t('users.updateSuccess'))
      editDialogVisible.value = false
      await Promise.all([loadData(), loadStats()])
    } else {
      ElMessage.error(response.error?.message || t('common.failed'))
    }
  } catch (error) {
    ElMessage.error(t('common.failed'))
  } finally {
    updating.value = false
  }
}

const handleToggle = async (user: UserType) => {
  try {
    const response = await userApi.updateUser(user.id, { isEnabled: !user.isEnabled })
    if (response.success) {
      user.isEnabled = !user.isEnabled
      ElMessage.success(user.isEnabled ? t('common.enabled') : t('common.disabled'))
    } else {
      ElMessage.error(response.error?.message || t('common.failed'))
    }
  } catch (error) {
    ElMessage.error(t('common.failed'))
  }
}

const handleDelete = async (user: UserType) => {
  try {
    // 命名插值走 t() 第二参（同 Storage.vue 的坑）：vue-i18n 会先消费
    // {name} 占位符，先取串再 replace 是空操作，确认框名字永远为空
    await ElMessageBox.confirm(t('users.deleteConfirm', { name: user.username }), t('common.confirm'), { type: 'warning', confirmButtonText: t('common.delete'), cancelButtonText: t('common.cancel') })
    const response = await userApi.deleteUser(user.id)
    if (response.success) {
      ElMessage.success(t('users.deleteSuccess'))
      await Promise.all([loadData(), loadStats()])
    } else {
      ElMessage.error(response.error?.message || t('common.failed'))
    }
  } catch { /* 用户取消 */ }
}

const openResetPasswordDialog = (user: UserType) => {
  resetPasswordForm.value = { userId: user.id, username: user.username, newPassword: '', confirmPassword: '' }
  resetPasswordDialogVisible.value = true
}

const handleResetPassword = async () => {
  if (!resetPasswordForm.value.newPassword) { ElMessage.warning(t('users.passwordRequired')); return }
  if (resetPasswordForm.value.newPassword.length < 6) { ElMessage.warning(t('users.passwordMinLength')); return }
  if (resetPasswordForm.value.newPassword !== resetPasswordForm.value.confirmPassword) { ElMessage.warning(t('users.passwordMismatch')); return }
  
  try {
    const response = await userApi.resetPassword(resetPasswordForm.value.userId, { newPassword: resetPasswordForm.value.newPassword })
    if (response.success) {
      ElMessage.success(t('users.resetPasswordSuccess'))
      resetPasswordDialogVisible.value = false
    } else {
      ElMessage.error(response.error?.message || t('common.failed'))
    }
  } catch (error) {
    ElMessage.error(t('common.failed'))
  }
}

const handlePageChange = (page: number) => {
  currentPage.value = page
  loadData()
}

onMounted(() => {
  loadData()
  loadStats()
})
</script>

<template>
  <div class="users-page">
    <div class="page-header page-header--with-actions">
      <div class="header-left">
        <h1>{{ t('users.title') }}</h1>
        <p>{{ t('users.subtitle') }}</p>
      </div>
      <div class="header-actions">
        <el-button :icon="Refresh" @click="loadData" :loading="loading">{{ t('common.refresh') }}</el-button>
        <el-button type="primary" :icon="Plus" @click="openCreateDialog">{{ t('users.createUser') }}</el-button>
      </div>
    </div>

    <!-- 统计卡片 -->
    <div class="stats-grid">
      <div class="stat-card">
        <div class="stat-content">
          <div class="stat-icon icon-badge icon-badge--lg users"><el-icon :size="28"><UserFilled /></el-icon></div>
          <div class="stat-info"><div class="stat-value">{{ totalCount }}</div><div class="stat-label">{{ t('users.totalUsers') }}</div></div>
        </div>
      </div>
      <div class="stat-card">
        <div class="stat-content">
          <div class="stat-icon icon-badge icon-badge--lg admins"><el-icon :size="28"><Setting /></el-icon></div>
          <div class="stat-info"><div class="stat-value">{{ stats.adminCount }}</div><div class="stat-label">{{ t('users.adminCount') }}</div></div>
        </div>
      </div>
      <div class="stat-card">
        <div class="stat-content">
          <div class="stat-icon icon-badge icon-badge--lg enabled"><el-icon :size="28"><User /></el-icon></div>
          <div class="stat-info"><div class="stat-value">{{ stats.enabledCount }}</div><div class="stat-label">{{ t('users.enabledCount') }}</div></div>
        </div>
      </div>
      <div class="stat-card">
        <div class="stat-content">
          <div class="stat-icon icon-badge icon-badge--lg storage"><el-icon :size="28"><User /></el-icon></div>
          <div class="stat-info"><div class="stat-value">{{ formatSize(stats.totalUsedBytes) }}</div><div class="stat-label">{{ t('users.totalUsedSpace') }}</div></div>
        </div>
      </div>
    </div>

    <!-- 搜索栏 -->
    <div class="search-bar" @keyup.enter="handleSearch">
      <el-input v-model="searchTerm" :placeholder="t('users.searchPlaceholder')" :prefix-icon="Search" clearable @clear="handleSearch" style="width: 300px" />
    </div>

    <!-- 用户列表 -->
    <div class="users-list" v-loading="loading">
      <div v-for="user in users" :key="user.id" class="user-card" :class="{ disabled: !user.isEnabled }">
        <div class="user-avatar">
          <el-avatar :size="48" :style="{ background: getRoleInfo(user.role).color }">
            {{ (user.displayName || user.username).charAt(0).toUpperCase() }}
          </el-avatar>
          <div class="status-dot" :class="{ online: user.isEnabled }"></div>
        </div>
        
        <div class="user-info">
          <div class="user-name">
            <span class="name">{{ user.displayName || user.username }}</span>
            <el-tag :type="getRoleTagType(user.role)" size="small">{{ getRoleInfo(user.role).label }}</el-tag>
            <el-tag v-if="!user.isEnabled" type="info" size="small">{{ $t('users.disabledTag') }}</el-tag>
          </div>
          <div class="user-meta">
            <span class="username">@{{ user.username }}</span>
            <span v-if="user.email" class="email">{{ user.email }}</span>
          </div>
        </div>

        <div class="user-stats">
          <div class="stat-item">
            <span class="label">{{ t('users.usedSpace') }}</span>
            <span class="value">{{ formatSize(user.usedBytes || 0) }}</span>
            <div v-if="user.quotaBytes" class="quota-bar">
              <div class="quota-fill" :style="{ width: `${Math.min(100, (user.usedBytes || 0) / user.quotaBytes * 100)}%` }"></div>
            </div>
            <span v-if="user.quotaBytes" class="quota-text">/ {{ formatSize(user.quotaBytes) }}</span>
            <span v-else class="quota-text unlimited">{{ t('common.unlimited') }}</span>
          </div>
          <div class="stat-item">
            <span class="label">{{ t('users.lastLogin') }}</span>
            <span class="value">{{ formatDate(user.lastLoginAt) }}</span>
          </div>
        </div>

        <div class="user-actions">
          <el-tooltip :content="t('common.edit')" placement="top">
            <el-button text circle @click="openEditDialog(user)"><el-icon><Edit /></el-icon></el-button>
          </el-tooltip>
          <el-tooltip :content="t('users.resetPassword')" placement="top">
            <el-button text circle @click="openResetPasswordDialog(user)"><el-icon><Key /></el-icon></el-button>
          </el-tooltip>
          <el-tooltip :content="user.isEnabled ? t('common.disabled') : t('common.enabled')" placement="top">
            <el-switch :model-value="user.isEnabled" @change="handleToggle(user)" :disabled="user.role === 'SuperAdmin'" size="small" style="margin: 0 8px" />
          </el-tooltip>
          <el-tooltip :content="t('common.delete')" placement="top">
            <el-button text circle type="danger" @click="handleDelete(user)" :disabled="user.role === 'SuperAdmin'"><el-icon><Delete /></el-icon></el-button>
          </el-tooltip>
        </div>
      </div>

      <div v-if="loadFailed && users.length === 0 && !loading" class="empty-state">
        <el-icon :size="64" color="var(--el-color-danger)"><WarningFilled /></el-icon>
        <h3>{{ t('users.loadFailedTitle') }}</h3>
        <p>{{ t('users.loadFailedHint') }}</p>
        <el-button type="primary" @click="loadData">{{ t('common.retry') }}</el-button>
      </div>
      <div v-else-if="users.length === 0 && !loading" class="empty-state">
        <el-icon :size="64" color="var(--el-text-color-placeholder)"><UserFilled /></el-icon>
        <h3>{{ t('users.noUsers') }}</h3>
        <p>{{ t('users.createFirstUser') }}</p>
        <el-button type="primary" @click="openCreateDialog"><el-icon><Plus /></el-icon>{{ t('users.createUser') }}</el-button>
      </div>
    </div>

    <!-- 分页 -->
    <div class="pagination-wrapper" v-if="totalCount > pageSize">
      <el-pagination :current-page="currentPage" :page-size="pageSize" :total="totalCount" layout="total, prev, pager, next" @current-change="handlePageChange" />
    </div>

    <!-- 创建用户对话框 -->
    <el-drawer v-model="createDialogVisible" :title="t('users.createUser')" :size="drawerSize('420px', '38vw', '560px')" :close-on-click-modal="false">
      <el-form :model="newUser" label-position="top">
        <el-form-item :label="t('users.username')" required>
          <el-input v-model="newUser.username" :placeholder="t('users.usernamePlaceholder')" maxlength="30" show-word-limit />
        </el-form-item>
        <el-row :gutter="16">
          <el-col :span="12">
            <el-form-item :label="t('users.password')" required>
              <el-input v-model="newUser.password" type="password" :placeholder="t('users.passwordMinLength')" show-password />
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item :label="t('users.confirmPassword')" required>
              <el-input v-model="newUser.confirmPassword" type="password" :placeholder="t('users.confirmPasswordPlaceholder')" show-password />
            </el-form-item>
          </el-col>
        </el-row>
        <el-form-item :label="t('users.displayName')">
          <el-input v-model="newUser.displayName" :placeholder="t('users.displayNamePlaceholder')" maxlength="50" />
        </el-form-item>
        <el-form-item :label="t('users.email')">
          <el-input v-model="newUser.email" type="email" :placeholder="t('users.optional')" />
        </el-form-item>
        <el-row :gutter="16">
          <el-col :span="12">
            <el-form-item :label="t('users.role')">
              <el-select v-model="newUser.role" style="width: 100%">
                <el-option v-for="r in roles" :key="r.value" :label="r.label()" :value="r.value">
                  <div style="display: flex; justify-content: space-between; align-items: center">
                    <span>{{ r.label() }}</span>
                    <span style="font-size: 12px; color: var(--el-text-color-placeholder)">{{ r.desc() }}</span>
                  </div>
                </el-option>
              </el-select>
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item :label="t('users.quota') + ' (GB)'">
              <el-input-number :model-value="newUser.quotaGB" @update:model-value="newUser.quotaGB = $event == null ? null : Number($event)" :min="0" :max="10240" :step="1" style="width: 100%" />
              <div class="form-tip">{{ t('users.quotaHint') }}</div>
            </el-form-item>
          </el-col>
        </el-row>
      </el-form>
      <template #footer>
        <el-button @click="createDialogVisible = false">{{ t('common.cancel') }}</el-button>
        <el-button type="primary" @click="handleCreateUser" :loading="creating">{{ t('common.create') }}</el-button>
      </template>
    </el-drawer>

    <!-- 编辑用户抽屉 -->
    <el-drawer v-model="editDialogVisible" :title="t('users.editUser')" :size="drawerSize('420px', '38vw', '560px')" :close-on-click-modal="false">
      <el-form :model="editForm" label-position="top">
        <el-form-item :label="t('users.username')">
          <el-input :model-value="editUser?.username" disabled />
        </el-form-item>
        <el-form-item :label="t('users.displayName')">
          <el-input v-model="editForm.displayName" :placeholder="t('users.optional')" maxlength="50" />
        </el-form-item>
        <el-form-item :label="t('users.email')">
          <el-input v-model="editForm.email" type="email" :placeholder="t('users.optional')" />
        </el-form-item>
        <el-row :gutter="16">
          <el-col :span="12">
            <el-form-item :label="t('users.role')">
              <el-select v-model="editForm.role" style="width: 100%" :disabled="editUser?.role === 'SuperAdmin'">
                <el-option v-for="r in roles" :key="r.value" :label="r.label()" :value="r.value" />
              </el-select>
            </el-form-item>
          </el-col>
          <el-col :span="12">
            <el-form-item :label="t('users.quota') + ' (GB)'">
              <el-input-number :model-value="editForm.quotaGB" @update:model-value="editForm.quotaGB = $event == null ? null : Number($event)" :min="0" :max="10240" :step="1" style="width: 100%" />
              <div class="form-tip">{{ t('users.quotaHint') }}</div>
            </el-form-item>
          </el-col>
        </el-row>
        <el-form-item :label="t('common.status')">
          <el-switch :model-value="editForm.isEnabled" @update:model-value="editForm.isEnabled = Boolean($event)" :disabled="editUser?.role === 'SuperAdmin'" />
          <span style="margin-left: 8px; color: var(--el-text-color-secondary)">{{ editForm.isEnabled ? t('common.enabled') : t('common.disabled') }}</span>
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="editDialogVisible = false">{{ t('common.cancel') }}</el-button>
        <el-button type="primary" @click="handleUpdateUser" :loading="updating">{{ t('common.save') }}</el-button>
      </template>
    </el-drawer>

    <!-- 重置密码抽屉 -->
    <el-drawer v-model="resetPasswordDialogVisible" :title="t('users.resetPassword')" :size="drawerSize('360px', '32vw', '440px')" :close-on-click-modal="false">
      <el-form :model="resetPasswordForm" label-position="top">
        <el-form-item :label="t('users.username')">
          <el-input :model-value="resetPasswordForm.username" disabled />
        </el-form-item>
        <el-form-item :label="t('users.newPassword')" required>
          <el-input v-model="resetPasswordForm.newPassword" type="password" :placeholder="t('users.passwordMinLength')" show-password />
        </el-form-item>
        <el-form-item :label="t('users.confirmPassword')" required>
          <el-input v-model="resetPasswordForm.confirmPassword" type="password" :placeholder="t('users.confirmPasswordPlaceholder')" show-password />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="resetPasswordDialogVisible = false">{{ t('common.cancel') }}</el-button>
        <el-button type="primary" @click="handleResetPassword">{{ t('common.confirm') }}</el-button>
      </template>
    </el-drawer>
  </div>
</template>


<style lang="scss" scoped>
.users-page { padding: 0; }



// 统计卡的网格/卡片 chrome/图标阶梯/数值字号全部走 main.scss 的全局契约
//（.stats-grid auto-fit + .stat-card + .icon-badge--lg + 24px/700 数值），
// 此处只留本页的图标语气渐变
.stat-icon {
  &.users { background: linear-gradient(135deg, var(--el-color-primary), var(--el-color-primary-light-3)); }
  &.admins { background: linear-gradient(135deg, var(--el-color-warning), var(--el-color-warning-light-3)); }
  &.enabled { background: linear-gradient(135deg, var(--el-color-success), var(--el-color-success-light-3)); }
  &.storage { background: linear-gradient(135deg, var(--el-color-success), var(--el-color-success-light-3)); }
}

.search-bar { margin-bottom: 16px; }

.users-list { display: flex; flex-direction: column; gap: 12px; }
.user-card { background: var(--el-bg-color); border-radius: var(--mac-radius-card); padding: 20px 24px; border: 1px solid var(--mac-hairline); box-shadow: var(--card-shadow); display: flex; align-items: center; gap: 24px; transition: box-shadow var(--mac-duration-fast) ease, transform var(--mac-duration-fast) ease;
  &:hover { box-shadow: var(--card-shadow-hover); }
  &.disabled { opacity: 0.6; }
  
  .user-avatar { position: relative;
    .status-dot { position: absolute; bottom: 2px; right: 2px; width: 12px; height: 12px; border-radius: 50%; background: var(--el-text-color-placeholder); border: 2px solid var(--el-bg-color);
      &.online { background: var(--el-color-success); }
    }
  }
  
  .user-info { flex: 1; min-width: 0;
    .user-name { display: flex; align-items: center; gap: 8px; margin-bottom: 4px;
      .name { font-size: 16px; font-weight: 600; }
    }
    .user-meta { display: flex; gap: 16px; font-size: 13px; color: var(--el-text-color-secondary);
      .username { font-family: monospace; }
    }
  }
  
  .user-stats { display: flex; gap: 32px;
    .stat-item { display: flex; flex-direction: column; gap: 4px;
      .label { font-size: 12px; color: var(--el-text-color-secondary); }
      .value { font-size: 14px; font-weight: 500; }
      .quota-bar { width: 80px; height: 4px; background: var(--el-fill-color); border-radius: var(--mac-radius-pill); overflow: hidden;
        .quota-fill { height: 100%; background: linear-gradient(90deg, var(--el-color-success), var(--el-color-success-light-3)); border-radius: var(--mac-radius-pill); }
      }
      .quota-text { font-size: 12px; color: var(--el-text-color-secondary);
        &.unlimited { color: var(--el-color-success); }
      }
    }
  }
  
  .user-actions { display: flex; align-items: center; gap: 4px; }
}

.empty-state { text-align: center; padding: 60px 20px; background: var(--el-bg-color); border-radius: var(--mac-radius-card); border: 2px dashed var(--el-border-color);
  h3 { margin: 16px 0 8px; font-size: 16px; } p { margin: 0 0 20px; color: var(--el-text-color-secondary); }
}

.pagination-wrapper { margin-top: 20px; display: flex; justify-content: flex-end; }

.form-tip { font-size: 12px; color: var(--el-text-color-secondary); margin-top: 4px; }

@media (max-width: 768px) { 
  .user-card { flex-wrap: wrap; .user-stats { width: 100%; order: 3; } .user-actions { width: 100%; justify-content: flex-end; order: 4; } }
}
</style>
