import http from './http'
import { encodePathSegments } from '@/utils/url'
import type { ApiResponse, PagedResult, MediaItem, MediaMetadata } from '@/types'

export type MediaType = 'image' | 'video' | 'audio'

// 转码能力状态（配置页展示：编码器与码率阶梯）
export interface TranscodeStatus {
  ffmpegAvailable: boolean
  encoder: string
  isHardwareEncoder: boolean
  rungs: { height: number; maxBitrateKbps: number; name: string }[]
}

export const mediaApi = {
  // 媒体列表：按类型聚合，创建时间倒序，可选月份过滤
  async getList(
    type: MediaType,
    options?: { month?: string; page?: number; pageSize?: number }
  ): Promise<ApiResponse<PagedResult<MediaItem>>> {
    return http.get('/media', {
      params: { type, ...options }
    })
  },

  // 批量元数据（一次一页）：图片尺寸、视频/音频时长
  async getMetadata(paths: string[]): Promise<ApiResponse<MediaMetadata[]>> {
    return http.post('/media/metadata', { paths })
  },

  // 转码能力状态：ffmpeg 可用性、当前编码器（硬件/软件）、码率阶梯
  async getTranscodeStatus(): Promise<ApiResponse<TranscodeStatus>> {
    return http.get('/media/stream/status')
  },

  // 清空全部 HLS 转码缓存（管理员）：下次播放按需重新转码。
  // freedBytes 是实际释放的磁盘空间
  async clearTranscodeCache(): Promise<ApiResponse<{ freedBytes: number }>> {
    return http.delete('/media/stream/cache')
  },

  // HLS 播放流 URL：首次请求触发 ffmpeg 按需转码，之后命中缓存。
  // 分片与播放列表由 query 寻址（variant/segment），播放器只挂这个基础 URL
  getStreamUrl: (path: string): string =>
    `/api/v1/media/stream/${encodePathSegments(path).replace(/^\//, '')}`
}
