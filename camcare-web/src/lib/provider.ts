import { api, ApiError } from './api'

export type ProviderStatus = 'draft' | 'pending' | 'verified' | 'rejected' | 'suspended'
export type ProviderType = 'individual' | 'company'
export type DocStatus = 'pending' | 'approved' | 'rejected'

export type Category = { id: string; name: string; defaultBookingType: 'fixed_price' | 'quote_based' }

export type MyApplication = {
  providerId: string
  status: ProviderStatus
  businessName: string
  type: ProviderType
  bio: string | null
  categoryIds: string[]
  documents: { docType: string; status: DocStatus; rejectReason: string | null; uploadedAt: string }[]
  decisionNote: string | null
  submittedAt: string | null
  verifiedAt: string | null
}

export type UploadedDocument = { fileKey: string; docType: string; contentType: string; size: number }

export type ApplicationBody = {
  businessName: string
  type: ProviderType
  bio: string | null
  categoryIds: string[]
  documents: { docType: string; fileKey: string }[]
}

export const providerApi = {
  categories: (language: string) => api<Category[]>('categories', { query: { lang: language }, auth: false }),
  /** Null when this person has not applied yet. */
  myApplication: async () => {
    try {
      return await api<MyApplication>('provider/application')
    } catch (error) {
      if (error instanceof ApiError && error.code === 'provider.no_application') return null
      throw error
    }
  },
  requiredDocuments: (categoryIds: string[]) => {
    const query = new URLSearchParams(categoryIds.map((id) => ['categoryIds', id]))
    return api<string[]>(`/api/v1/provider/required-documents?${query}`)
  },
  uploadDocument: (docType: string, file: Blob, filename: string) => {
    const form = new FormData()
    form.append('docType', docType)
    form.append('file', file, filename)
    return api<UploadedDocument>('provider/documents', { method: 'POST', body: form })
  },
  submit: (body: ApplicationBody) => api<{ providerId: string; status: ProviderStatus }>('provider/application', { method: 'POST', body }),
  /** Corrects an application that is still waiting. Only new documents are listed; the others stay. */
  change: (body: ApplicationBody) => api<{ providerId: string; status: ProviderStatus }>('provider/application', { method: 'PUT', body }),
}

export const maxPhotoBytes = 5 * 1024 * 1024
export const maxPdfBytes = 8 * 1024 * 1024

/**
 * Gets a picked file ready for upload: PDFs go as they are (up to 8 MB); photos larger than the backend's 5 MB
 * are redrawn as a JPEG of at most 2000 px, which keeps an ID card readable. Returns null when the file cannot be used.
 */
export async function prepareDocument(file: File): Promise<{ blob: Blob; name: string } | { error: 'type' | 'size' }> {
  if (file.type === 'application/pdf' || file.name.toLowerCase().endsWith('.pdf')) {
    return file.size <= maxPdfBytes ? { blob: file, name: file.name } : { error: 'size' }
  }
  if (!['image/jpeg', 'image/png'].includes(file.type)) {
    // HEIC from iPhones and other formats: the browser can usually redraw them as JPEG.
    if (!file.type.startsWith('image/')) return { error: 'type' }
  }
  if (file.size <= maxPhotoBytes && ['image/jpeg', 'image/png'].includes(file.type)) return { blob: file, name: file.name }

  try {
    const bitmap = await createImageBitmap(file)
    const scale = Math.min(1, 2000 / Math.max(bitmap.width, bitmap.height))
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(bitmap.width * scale)
    canvas.height = Math.round(bitmap.height * scale)
    canvas.getContext('2d')!.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
    const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/jpeg', 0.85))
    if (!blob) return { error: 'type' }
    return blob.size <= maxPhotoBytes ? { blob, name: file.name.replace(/\.[^.]+$/, '') + '.jpg' } : { error: 'size' }
  } catch {
    return { error: 'type' }
  }
}
