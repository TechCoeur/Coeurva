/** Saves a blob (e.g. an axios `responseType: 'blob'` payload) as a file download. */
export function downloadBlob(data: BlobPart, filename: string, type?: string) {
  const url = URL.createObjectURL(data instanceof Blob ? data : new Blob([data], type ? { type } : undefined))
  const a = document.createElement('a')
  a.href = url
  a.download = filename
  document.body.appendChild(a)
  a.click()
  a.remove()
  URL.revokeObjectURL(url)
}
