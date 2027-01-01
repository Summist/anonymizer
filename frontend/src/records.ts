// Все записи вымышлены. Повтор первой строки показывает сохранение связи.
const samples = [
  ["Анна К.", "anna@example.org"],
  ["Марк Л.", "mark@example.org"],
  ["София Р.", "sonya@example.org"],
  ["Иван М.", "ivan@example.org"],
  ["Анна К.", "anna@example.org"],
  ["Олег С.", "oleg@example.org"],
]
// В архитектуре определён формат маркера. Суммы в примере условные,
// ключа проекта и доступа к каталогу у демонстрации нет.
function demoMarkers(category: string, values: string[], checksums: string[]) {
  const distinct = [...new Set(values)]

  return values.map(value => {
    const index = distinct.indexOf(value)
    return `⟦ANON-P1-${category}-${index + 1}-1-${checksums[index]}⟧`
  })
}

const names = demoMarkers(
  "NAME",
  samples.map(([name]) => name),
  ["7B2F", "39AD", "A15C", "83D6", "E624"],
)

const addresses = demoMarkers(
  "EMAIL",
  samples.map(([, email]) => email),
  ["814A", "B12C", "07FA", "C4F1", "18DF"],
)

export const records = samples.map(([name, email], index) => ({
  id: String(index + 1).padStart(2, "0"),
  name,
  email,
  alias: names[index],
  address: addresses[index],
}))

export const nameField = 1
export const emailField = 2
export const allFields = nameField | emailField

// Сцене, таблице и файлу нужен один и тот же результат выбора столбцов.
export function outputValues(row: number, selection: number) {
  const item = records[row]

  return [
    selection & nameField ? item.alias : item.name,
    selection & emailField ? item.address : item.email,
  ]
}

// Перенос после категории только для узких ячеек. Сам маркер остаётся целым.
export function markerLines(value: string) {
  const split = value.split("-", 3).join("-").length + 1
  return [value.slice(0, split), value.slice(split)]
}

export type Flow = "loop" | "detail"
export type Process = {
  flow: Flow
  position: number
  fields: number
}

// Одна строка проходит от входной кромки до выходной.
// Последняя часть такта отведена на проявление маркеров и чтение.
export const arrival = .78
export const settled = .94

export function passage(process: Process, row: number) {
  const phase = (process.position - row - .05) / (arrival - .05)
  return Math.max(0, Math.min(1, phase))
}

export function progress(process: Process) {
  const row = Math.min(records.length - 1, Math.floor(process.position))
  const changed = process.position - row >= arrival
  const count = process.flow === "detail" ? row + Number(changed) : 0
  return { row, count, changed }
}
