<script setup lang="ts">
import { ref, onMounted, computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { Plus, Refresh, Delete, Check, FolderOpened, Box, InfoFilled, Edit, Warning, Back, Folder } from '@element-plus/icons-vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { storageApi, type StoragePool, type StorageOverview, type DirectoryItem } from '@/api/storage'
import { formatSize, getPoolStatusInfo, getUsageColor as getUsageColorFromFormat } from '@/utils/format'
import { useDrawerSize } from '@/utils/useIsMobile'

const { t } = useI18n()
const loading = ref(false)
const overview = ref<StorageOverview | null>(null)
const pools = ref<StoragePool[]>([])
const createDialogVisible = ref(false)
const editDialogVisible = ref(false)
const pathDialogVisible = ref(false)
const editingPool = ref<StoragePool | null>(null)
const creating = ref(false)
const updating = ref(false)
// 模态统一右侧抽屉：窄屏全宽，宽屏 clamp 随视口连续缩放
const drawerSize = useDrawerSize()

const poolForm = ref({ name: '', mountPath: '', description: '', maxCapacityGB: 0 as number | null })

// 目录浏览相关
const browsingPath = ref('')
const parentPath = ref<string | null>(null)
const directories = ref<DirectoryItem[]>([])
const browsingLoading = ref(false)

// 用量/健康语义色与渐变：2026-10-21 设计审计收敛到 format.ts 的
// getUsageColor（原私有十六进制与 Dashboard/SystemInfo 两套漂移）。
// 渐变用 light-3 派生保持"同色系双 stop"的既有观感，暗色自动跟随
const getUsageColor = getUsageColorFromFormat

const getUsageGradient = (percentage: number): string =>
  `linear-gradient(90deg, ${getUsageColorFromFormat(percentage)}, var(--el-color-${percentage >= 90 ? 'danger' : percentage >= 70 ? 'warning' : 'success'}-light-3))`

const healthStatus = computed(() => {
  if (!overview.value) return { text: t('dashboard.unknown'), color: 'var(--el-text-color-placeholder)' }
  const status = overview.value.healthStatus
  if (status === 'Healthy' || status === '正常') return { text: t('storage.healthy'), color: 'var(--el-color-success)' }
  if (status === 'Warning') return { text: t('common.warning'), color: 'var(--el-color-warning)' }
  return { text: status || t('dashboard.unknown'), color: 'var(--el-text-color-placeholder)' }
})

const loadData = async () => {
  loading.value = true
  try {
    const [overviewRes, poolsRes] = await Promise.all([storageApi.getOverview(), storageApi.getPools()])
    if (overviewRes.success && overviewRes.data) overview.value = overviewRes.data
    if (poolsRes.success && poolsRes.data) pools.value = poolsRes.data
  } catch (e) { console.error('Failed to load storage pools', e) }
  finally { loading.value = false }
}

const openCreateDialog = () => {
  poolForm.value = { name: '', mountPath: '', description: '', maxCapacityGB: 0 }
  createDialogVisible.value = true
}

const openPathDialog = async () => {
  pathDialogVisible.value = true
  browsingPath.value = poolForm.value.mountPath || ''
  await browseDirectory(browsingPath.value || undefined)
}

const browseDirectory = async (path?: string) => {
  browsingLoading.value = true
  try {
    const result = await storageApi.browseDirectories(path)
    if (result.success && result.data) {
      browsingPath.value = result.data.currentPath || ''
      parentPath.value = result.data.parentPath ?? null
      directories.value = result.data.directories || []
    }
  } catch (e) { console.error('Failed to browse directory', e) }
  finally { browsingLoading.value = false }
}

const selectDirectory = (dir: DirectoryItem) => {
  browseDirectory(dir.path)
}

const goToParent = () => {
  if (parentPath.value) browseDirectory(parentPath.value)
  else browseDirectory(undefined)
}

const confirmPath = () => {
  if (browsingPath.value) {
    poolForm.value.mountPath = browsingPath.value
    pathDialogVisible.value = false
  } else {
    ElMessage.warning(t('storage.pathRequired'))
  }
}

const handleCreate = async () => {
  if (!poolForm.value.name.trim()) { ElMessage.warning(t('storage.nameRequired')); return }
  if (!poolForm.value.mountPath.trim()) { ElMessage.warning(t('storage.pathRequired')); return }
  creating.value = true
  try {
    const maxCapacityGB = poolForm.value.maxCapacityGB
    const maxCapacityBytes = maxCapacityGB != null && maxCapacityGB > 0
      ? maxCapacityGB * 1024 * 1024 * 1024
      : undefined
    const result = await storageApi.createPool({
      name: poolForm.value.name.trim(),
      mountPath: poolForm.value.mountPath.trim(),
      description: poolForm.value.description.trim(),
      maxCapacityBytes
    })
    if (result.success) {
      ElMessage.success(t('storage.createSuccess'))
      createDialogVisible.value = false
      await loadData()
    } else { ElMessage.error(result.error?.message || t('common.failed')) }
  } catch (e: any) { ElMessage.error(e.message || t('common.failed')) }
  finally { creating.value = false }
}

const openEditDialog = (pool: StoragePool) => {
  editingPool.value = pool
  const maxCapacityGB = pool.maxCapacityBytes ? Math.round(pool.maxCapacityBytes / 1024 / 1024 / 1024) : 0
  poolForm.value = { name: pool.name, mountPath: pool.mountPath, description: pool.description || '', maxCapacityGB }
  editDialogVisible.value = true
}

const handleUpdate = async () => {
  if (!editingPool.value) return
  if (!poolForm.value.name.trim()) { ElMessage.warning(t('storage.nameRequired')); return }
  updating.value = true
  try {
    const maxCapacityGB = poolForm.value.maxCapacityGB
    const maxCapacityBytes = maxCapacityGB != null && maxCapacityGB > 0
      ? maxCapacityGB * 1024 * 1024 * 1024
      : 0  // 0 means no limit
    const result = await storageApi.updatePool(editingPool.value.id, {
      name: poolForm.value.name.trim(),
      description: poolForm.value.description.trim(),
      maxCapacityBytes
    })
    if (result.success) {
      ElMessage.success(t('storage.updateSuccess'))
      editDialogVisible.value = false
      await loadData()
    } else { ElMessage.error(result.error?.message || t('common.failed')) }
  } catch (e: any) { ElMessage.error(e.message || t('common.failed')) }
  finally { updating.value = false }
}

const handleSetDefault = async (pool: StoragePool) => {
  try {
    const result = await storageApi.setDefault(pool.id)
    if (result.success) {
      ElMessage.success(t('common.success'))
      await loadData()
    } else { ElMessage.error(result.error?.message || t('common.failed')) }
  } catch (e: any) { ElMessage.error(e.message || t('common.failed')) }
}

const handleDelete = async (pool: StoragePool) => {
  if (pool.isDefault) { ElMessage.warning(t('storage.cannotDeleteDefault')); return }
  try {
    // 命名插值走 t() 第二参：不要先取字符串再 replace('{name}', ...)——
    // vue-i18n 的占位符就是 {name}，无参 t() 会先把它替换成空串，
    // 事后的 replace 是空操作，确认框里名字永远是空的（E2E 走查实证）
    await ElMessageBox.confirm(t('storage.deletePoolConfirm', { name: pool.name }), t('common.confirm'), { type: 'warning', confirmButtonText: t('common.delete'), cancelButtonText: t('common.cancel') })
    const result = await storageApi.deletePool(pool.id)
    if (result.success) { ElMessage.success(t('storage.deleteSuccess')); await loadData() }
    else { ElMessage.error(result.error?.message || t('common.failed')) }
  } catch (e: any) { if (e !== 'cancel') ElMessage.error(e.message || t('common.failed')) }
}

onMounted(() => loadData())
</script>

<template>
  <div class="storage-page">
    <div class="page-header page-header--with-actions">
      <div class="header-left">
        <h1>{{ t('storage.title') }}</h1>
        <p>{{ t('storage.subtitle') }}</p>
      </div>
      <div class="header-actions">
        <el-button :icon="Refresh" @click="loadData" :loading="loading">{{ t('common.refresh') }}</el-button>
        <el-button type="primary" :icon="Plus" @click="openCreateDialog">{{ t('storage.createPool') }}</el-button>
      </div>
    </div>

    <div class="overview-grid">
      <div class="overview-main">
        <div class="main-header">
          <div class="main-icon"><el-icon :size="28"><Box /></el-icon></div>
          <div class="main-title">
            <h3>{{ t('storage.overview') }}</h3>
            <p>{{ t('storage.subtitle') }}</p>
          </div>
          <div v-if="overview?.hasCapacityLimit" class="main-percentage" :style="{ color: getUsageColor(overview?.usagePercentage || 0) }">
            {{ (overview?.usagePercentage || 0).toFixed(1) }}%
          </div>
        </div>
        <div v-if="overview?.hasCapacityLimit" class="main-bar">
          <div class="bar-track">
            <div class="bar-fill" :style="{ width: `${overview?.usagePercentage || 0}%`, background: getUsageGradient(overview?.usagePercentage || 0) }"></div>
          </div>
        </div>
        <div class="main-stats">
          <div class="stat"><span class="label">{{ t('storage.usedSpace') }}</span><span class="value">{{ formatSize(overview?.usedBytes || 0) }}</span></div>
          <div class="stat"><span class="label">{{ t('storage.availableSpace') }}</span><span class="value success">{{ formatSize(overview?.availableBytes || 0) }}</span></div>
          <div class="stat"><span class="label">{{ t('storage.totalCapacity') }}</span><span class="value">{{ formatSize(overview?.folderSizeBytes || 0) }}</span></div>
        </div>
      </div>

      <div class="overview-card">
        <div class="card-icon pools"><el-icon :size="24"><FolderOpened /></el-icon></div>
        <div class="card-info"><div class="card-value">{{ overview?.poolCount || 0 }}</div><div class="card-label">{{ t('storage.pools') }}</div></div>
      </div>

      <div class="overview-card">
        <div class="card-icon" :style="{ background: `color-mix(in srgb, ${healthStatus.color} 12%, transparent)`, color: healthStatus.color }">
          <el-icon :size="24"><InfoFilled /></el-icon>
        </div>
        <div class="card-info"><div class="card-value" :style="{ color: healthStatus.color }">{{ healthStatus.text }}</div><div class="card-label">{{ t('storage.systemStatus') }}</div></div>
      </div>
    </div>

    <div class="pools-section">
      <div class="section-header"><h2>{{ t('storage.pools') }}</h2><span class="count">{{ pools.length }}</span></div>
      
      <div class="pools-list" v-loading="loading">
        <div v-for="pool in pools" :key="pool.id" class="pool-item" :class="{ 'is-default': pool.isDefault }">
          <div class="pool-left">
            <div class="pool-icon"><el-icon :size="28"><FolderOpened /></el-icon></div>
            <div class="pool-info">
              <div class="pool-name">
                {{ pool.name }}
                <el-tag v-if="pool.isDefault" type="primary" size="small" effect="light">{{ t('storage.default') }}</el-tag>
                <el-tag :type="getPoolStatusInfo(pool.status).type" size="small">{{ getPoolStatusInfo(pool.status).text }}</el-tag>
              </div>
              <div class="pool-path">{{ pool.mountPath }}</div>
              <div class="pool-desc" v-if="pool.description">{{ pool.description }}</div>
            </div>
          </div>

          <div class="pool-center">
            <div class="usage-info">
              <div class="usage-header">
                <span class="usage-text">{{ formatSize(pool.usedBytes || 0) }} / {{ formatSize(pool.folderSizeBytes || 0) }}</span>
                <span class="usage-percent" v-if="pool.maxCapacityBytes" :style="{ color: getUsageColor(pool.usagePercentage || 0) }">{{ (pool.usagePercentage || 0).toFixed(1) }}%</span>
                <span class="usage-percent" v-else>-</span>
              </div>
              <div v-if="pool.maxCapacityBytes" class="usage-bar">
                <div class="bar-fill" :style="{ width: `${pool.usagePercentage || 0}%`, background: getUsageGradient(pool.usagePercentage || 0) }"></div>
              </div>
              <div class="capacity-limit" v-if="pool.maxCapacityBytes">
                <el-icon :size="12"><Warning /></el-icon>
                <span>{{ t('storage.capacityLimit') }}: {{ formatSize(pool.maxCapacityBytes) }}</span>
              </div>
            </div>
          </div>

          <div class="pool-actions">
            <el-tooltip :content="t('common.edit')" placement="top">
              <el-button text circle @click="openEditDialog(pool)"><el-icon><Edit /></el-icon></el-button>
            </el-tooltip>
            <el-tooltip v-if="!pool.isDefault" :content="t('storage.setDefault')" placement="top">
              <el-button text circle @click="handleSetDefault(pool)"><el-icon><Check /></el-icon></el-button>
            </el-tooltip>
            <el-tooltip v-if="!pool.isDefault" :content="t('common.delete')" placement="top">
              <el-button text circle type="danger" @click="handleDelete(pool)"><el-icon><Delete /></el-icon></el-button>
            </el-tooltip>
          </div>
        </div>

        <div v-if="pools.length === 0 && !loading" class="empty-state">
          <div class="empty-icon"><el-icon :size="64"><Box /></el-icon></div>
          <h3>{{ t('storage.noPools') }}</h3>
          <p>{{ t('storage.createPoolHint') }}</p>
          <el-button type="primary" @click="openCreateDialog"><el-icon><Plus /></el-icon>{{ t('storage.createPool') }}</el-button>
        </div>
      </div>
    </div>

    <!-- 新建存储池抽屉 -->
    <el-drawer v-model="createDialogVisible" :title="t('storage.createPool')" :size="drawerSize('420px', '38vw', '560px')" :close-on-click-modal="false">
      <el-form :model="poolForm" label-position="top">
        <el-form-item :label="t('storage.poolName')" required>
          <el-input v-model="poolForm.name" :placeholder="t('storage.poolNamePlaceholder')" maxlength="50" show-word-limit />
        </el-form-item>
        <el-form-item :label="t('storage.mountPath')" required>
          <div class="path-input-wrapper">
            <el-input v-model="poolForm.mountPath" :placeholder="t('storage.selectPathHint')" readonly />
            <el-button type="primary" @click="openPathDialog"><el-icon><FolderOpened /></el-icon>{{ t('storage.selectPath') }}</el-button>
          </div>
          <div class="form-tip"><el-icon><InfoFilled /></el-icon><span>{{ t('storage.selectDirHint') }}</span></div>
        </el-form-item>
        <el-form-item :label="t('storage.maxCapacity')">
          <el-input-number :model-value="poolForm.maxCapacityGB" @update:model-value="poolForm.maxCapacityGB = $event == null ? null : Number($event)" :min="0" :max="102400" :step="10" :placeholder="t('storage.noLimitHint')" style="width: 100%" />
          <div class="form-tip"><el-icon><InfoFilled /></el-icon><span>{{ t('storage.noLimitHint') }}</span></div>
        </el-form-item>
        <el-form-item :label="t('storage.description')">
          <el-input v-model="poolForm.description" type="textarea" :rows="3" :placeholder="t('storage.descriptionPlaceholder')" maxlength="200" show-word-limit />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="createDialogVisible = false">{{ t('common.cancel') }}</el-button>
        <el-button type="primary" @click="handleCreate" :loading="creating">{{ t('common.create') }}</el-button>
      </template>
    </el-drawer>

    <!-- 编辑存储池抽屉 -->
    <el-drawer v-model="editDialogVisible" :title="t('storage.editPool')" :size="drawerSize('420px', '38vw', '560px')" :close-on-click-modal="false">
      <el-form :model="poolForm" label-position="top">
        <el-form-item :label="t('storage.poolName')" required>
          <el-input v-model="poolForm.name" :placeholder="t('storage.poolName')" maxlength="50" show-word-limit />
        </el-form-item>
        <el-form-item :label="t('storage.mountPath')">
          <el-input :model-value="poolForm.mountPath" disabled />
          <div class="form-tip warning"><el-icon><Warning /></el-icon><span>{{ t('storage.pathCannotModify') }}</span></div>
        </el-form-item>
        <el-form-item :label="t('storage.maxCapacity')">
          <el-input-number :model-value="poolForm.maxCapacityGB" @update:model-value="poolForm.maxCapacityGB = $event == null ? null : Number($event)" :min="0" :max="102400" :step="10" :placeholder="t('storage.cancelLimitHint')" style="width: 100%" />
          <div class="form-tip"><el-icon><InfoFilled /></el-icon><span>{{ t('storage.cancelLimitHint') }}</span></div>
        </el-form-item>
        <el-form-item :label="t('storage.description')">
          <el-input v-model="poolForm.description" type="textarea" :rows="3" :placeholder="t('storage.descriptionPlaceholder')" maxlength="200" show-word-limit />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="editDialogVisible = false">{{ t('common.cancel') }}</el-button>
        <el-button type="primary" @click="handleUpdate" :loading="updating">{{ t('common.save') }}</el-button>
      </template>
    </el-drawer>

    <!-- 目录选择抽屉 -->
    <el-drawer v-model="pathDialogVisible" :title="t('storage.selectPath')" :size="drawerSize('520px', '46vw', '760px')" :close-on-click-modal="false">
      <div class="path-browser">
        <div class="browser-header">
          <el-button :icon="Back" :disabled="!parentPath && !browsingPath" @click="goToParent" size="small">{{ t('storage.goBack') }}</el-button>
          <div class="current-path">
            <el-icon><Folder /></el-icon>
            <span>{{ browsingPath || t('storage.myComputer') }}</span>
          </div>
        </div>
        <div class="browser-content" v-loading="browsingLoading">
          <div v-if="directories.length === 0 && !browsingLoading" class="empty-dir">
            <el-icon :size="48" color="var(--el-text-color-placeholder)"><Folder /></el-icon>
            <p>{{ t('storage.emptyDir') }}</p>
          </div>
          <div v-for="dir in directories" :key="dir.path" class="dir-item" @dblclick="selectDirectory(dir)">
            <el-icon :size="20" color="var(--el-color-warning)"><Folder /></el-icon>
            <span class="dir-name">{{ dir.name }}</span>
            <el-button text size="small" @click.stop="selectDirectory(dir)">{{ t('storage.open') }}</el-button>
          </div>
        </div>
      </div>
      <template #footer>
        <div class="path-dialog-footer">
          <div class="selected-path">
            <span class="label">{{ t('storage.selected') }}:</span>
            <span class="path">{{ browsingPath || t('storage.notSelected') }}</span>
          </div>
          <div class="actions">
            <el-button @click="pathDialogVisible = false">{{ t('common.cancel') }}</el-button>
            <el-button type="primary" @click="confirmPath" :disabled="!browsingPath">{{ t('common.confirm') }}</el-button>
          </div>
        </div>
      </template>
    </el-drawer>
  </div>
</template>

<style lang="scss" scoped>
.storage-page { padding: 0; }


.overview-grid { display: grid; grid-template-columns: 2fr 1fr 1fr; gap: 16px; margin-bottom: 32px; }
.overview-main { background: var(--el-bg-color); border-radius: var(--mac-radius-container); padding: 24px; border: 1px solid var(--el-border-color-lighter);
  .main-header { display: flex; align-items: center; gap: 16px; margin-bottom: 20px;
    .main-icon { width: 56px; height: 56px; border-radius: var(--mac-radius-card); background: linear-gradient(135deg, var(--el-color-primary), var(--el-color-primary-light-3)); display: flex; align-items: center; justify-content: center; color: white; }
    .main-title { flex: 1; h3 { margin: 0; font-size: 16px; font-weight: 600; } p { margin: 4px 0 0; font-size: 13px; color: var(--el-text-color-secondary); } }
    .main-percentage { font-size: 32px; font-weight: 700; }
  }
  .main-bar { margin-bottom: 20px;
    .bar-track { height: 12px; background: var(--el-fill-color); border-radius: var(--mac-radius-pill); overflow: hidden; border: 1px solid var(--el-border-color-lighter);
      .bar-fill { height: 100%; border-radius: var(--mac-radius-pill); transition: width var(--mac-duration-base) ease; }
    }
  }
  .main-stats { display: flex; gap: 24px;
    .stat { .label { display: block; font-size: 13px; color: var(--el-text-color-secondary); margin-bottom: 4px; }
      .value { font-size: 16px; font-weight: 600; &.success { color: var(--el-color-success); } }
    }
  }
}
.overview-card { background: var(--el-bg-color); border-radius: var(--mac-radius-container); padding: 24px; border: 1px solid var(--el-border-color-lighter); display: flex; flex-direction: column; justify-content: center; align-items: center; text-align: center;
  .card-icon { width: 56px; height: 56px; border-radius: var(--mac-radius-card); display: flex; align-items: center; justify-content: center; margin-bottom: 16px;
    &.pools { background: linear-gradient(135deg, var(--el-color-warning), var(--el-color-warning-light-3)); color: white; }
  }
  .card-info { .card-value { font-size: 28px; font-weight: 700; } .card-label { font-size: 14px; color: var(--el-text-color-secondary); margin-top: 4px; } }
}

.pools-section {
  .section-header { display: flex; align-items: center; gap: 12px; margin-bottom: 16px;
    h2 { margin: 0; font-size: 16px; font-weight: 600; }
    .count { font-size: 14px; color: var(--el-text-color-secondary); background: var(--el-fill-color); padding: 2px 10px; border-radius: var(--mac-radius-control); }
  }
}
.pools-list { display: flex; flex-direction: column; gap: 12px; }
.pool-item { background: var(--el-bg-color); border-radius: var(--mac-radius-card); padding: 20px 24px; border: 1px solid var(--mac-hairline); box-shadow: var(--card-shadow); display: flex; align-items: center; gap: 24px; transition: box-shadow var(--mac-duration-fast) ease;
  &:hover { box-shadow: var(--card-shadow-hover); }
  &.is-default { border-color: var(--el-color-primary-light-5); background: color-mix(in srgb, var(--el-color-primary) 3%, transparent); }
  .pool-left { display: flex; align-items: center; gap: 16px; flex: 1; min-width: 0;
    .pool-icon { width: 52px; height: 52px; border-radius: var(--mac-radius-card); background: linear-gradient(135deg, var(--el-color-warning), var(--el-color-warning-light-3)); display: flex; align-items: center; justify-content: center; color: white; flex-shrink: 0; }
    .pool-info { min-width: 0;
      .pool-name { display: flex; align-items: center; gap: 8px; font-size: 16px; font-weight: 600; flex-wrap: wrap; }
      .pool-path { font-size: 13px; color: var(--el-text-color-secondary); font-family: monospace; margin-top: 4px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
      .pool-desc { font-size: 12px; color: var(--el-text-color-secondary); margin-top: 4px; }
    }
  }
  .pool-center { width: 280px; flex-shrink: 0;
    .usage-info {
      .usage-header { display: flex; justify-content: space-between; margin-bottom: 8px;
        .usage-text { font-size: 13px; color: var(--el-text-color-secondary); }
        .usage-percent { font-size: 14px; font-weight: 600; }
      }
      .usage-bar { height: 8px; background: var(--el-fill-color); border-radius: var(--mac-radius-pill); overflow: hidden; border: 1px solid var(--el-border-color-lighter);
        .bar-fill { height: 100%; border-radius: var(--mac-radius-pill); transition: width var(--mac-duration-base) ease; }
      }
      .capacity-limit { display: flex; align-items: center; gap: 4px; margin-top: 6px; font-size: 12px; color: var(--el-color-warning); }
    }
  }
  .pool-actions { display: flex; gap: 4px; flex-shrink: 0; }
}

.empty-state { text-align: center; padding: 60px 20px; background: var(--el-bg-color); border-radius: var(--mac-radius-card); border: 2px dashed var(--el-border-color);
  .empty-icon { color: var(--el-text-color-placeholder); margin-bottom: 8px; }
  h3 { margin: 0 0 8px; font-size: 16px; } p { margin: 0 0 20px; color: var(--el-text-color-secondary); }
}

.form-tip { display: flex; align-items: center; gap: 6px; margin-top: 8px; font-size: 12px; color: var(--el-text-color-secondary);
  &.warning { color: var(--el-color-warning); }
}

.path-input-wrapper { display: flex; gap: 8px;
  .el-input { flex: 1; }
}

.path-browser {
  .browser-header { display: flex; align-items: center; gap: 16px; padding-bottom: 12px; border-bottom: 1px solid var(--el-border-color-lighter); margin-bottom: 12px;
    .current-path { display: flex; align-items: center; gap: 8px; font-size: 14px; color: var(--el-text-color-regular); flex: 1; overflow: hidden;
      span { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    }
  }
  // 抽屉是全高拉出的，目录列表跟着撑满剩余空间（原固定 320px 在抽屉里只剩一小条）
  .browser-content { height: calc(100vh - 280px); min-height: 320px; overflow-y: auto; border: 1px solid var(--el-border-color-lighter); border-radius: var(--mac-radius-control); padding: 8px;
    .empty-dir { display: flex; flex-direction: column; align-items: center; justify-content: center; height: 100%; color: var(--el-text-color-secondary);
      p { margin: 12px 0 0; }
    }
    .dir-item { display: flex; align-items: center; gap: 12px; padding: 10px 12px; border-radius: var(--mac-radius-pill); cursor: pointer; transition: background var(--mac-duration-fast);
      &:hover { background: var(--el-fill-color-light); }
      .dir-name { flex: 1; font-size: 14px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    }
  }
}

.path-dialog-footer { display: flex; justify-content: space-between; align-items: center; width: 100%;
  .selected-path { display: flex; align-items: center; gap: 8px; font-size: 13px; overflow: hidden;
    .label { color: var(--el-text-color-secondary); flex-shrink: 0; }
    .path { color: var(--el-color-primary); font-family: monospace; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  }
  .actions { display: flex; gap: 8px; flex-shrink: 0; }
}

@media (max-width: 1200px) { .overview-grid { grid-template-columns: 1fr; } .pool-item { flex-wrap: wrap; .pool-center { width: 100%; order: 3; } } }
@media (max-width: 768px) { .pool-item .pool-actions { width: 100%; justify-content: flex-end; } }
</style>