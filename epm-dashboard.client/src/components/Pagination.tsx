interface Props {
  page: number
  totalPages: number
  total: number
  pageSize: number
  onPage: (page: number) => void
  onPageSize: (size: number) => void
}

export function Pagination({ page, totalPages, total, pageSize, onPage, onPageSize }: Props) {
  const from = total === 0 ? 0 : (page - 1) * pageSize + 1
  const to = Math.min(page * pageSize, total)
  return (
    <div className="pagination">
      <span className="muted">
        {from}–{to} of {total}
      </span>
      <label>
        Rows
        <select value={pageSize} onChange={(e) => onPageSize(Number(e.target.value))}>
          {[10, 25, 50, 100].map((n) => (
            <option key={n}>{n}</option>
          ))}
        </select>
      </label>
      <button onClick={() => onPage(1)} disabled={page <= 1} aria-label="First page">
        «
      </button>
      <button onClick={() => onPage(page - 1)} disabled={page <= 1}>
        Prev
      </button>
      <span>
        Page {page} / {totalPages}
      </span>
      <button onClick={() => onPage(page + 1)} disabled={page >= totalPages}>
        Next
      </button>
      <button onClick={() => onPage(totalPages)} disabled={page >= totalPages} aria-label="Last page">
        »
      </button>
    </div>
  )
}
