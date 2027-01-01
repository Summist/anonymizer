import {
    defaultSelections,
    intersects,
    isCategory,
    selectionLimit,
    type EntityCategory,
    type WorkflowSelection,
} from "./anonymization-model.ts"
import type { ReviewState } from "./anonymization-batch-api.ts"

export type ReviewCategoryChoice = {
    category: EntityCategory
    total: number
    selected?: number
    enabled: boolean | null
}

/** Серверная политика и фактические выбранные диапазоны не всегда совпадают из-за пересечений. */
export function batchCategoryChoices(review: ReviewState): ReviewCategoryChoice[] {
    const result: ReviewCategoryChoice[] = []

    for (const [key, total] of Object.entries(review.categoryCounts ?? {})) {
        const category = Number(key)

        if (!isCategory(category) || total === undefined || total <= 0) {
            continue
        }

        const policy = review.categorySelections?.[category]
        const enabled = policy ?? (review.mode === "all" ? true : review.mode === "none" ? false : null)
        result.push({ category, total, selected: review.categorySelectedCounts?.[category], enabled })
    }

    return result.sort((left, right) => left.category - right.category)
}

export function legacyCategoryChoices(candidates: readonly WorkflowSelection[], selected: readonly WorkflowSelection[]): ReviewCategoryChoice[] {
    const totals = new Map<EntityCategory, number>()
    const selections = new Map<EntityCategory, number>()

    for (const item of candidates) {
        totals.set(item.category, (totals.get(item.category) ?? 0) + 1)
    }

    for (const item of selected) {
        selections.set(item.category, (selections.get(item.category) ?? 0) + 1)
    }

    return Array.from(totals, ([category, total]) => {
        const chosen = selections.get(category) ?? 0
        return { category, total, selected: chosen, enabled: chosen === 0 ? false : chosen === total ? true : null }
    }).sort((left, right) => left.category - right.category)
}

/** Сохраняет выбор других категорий; исключает пересечения до жадного выбора диапазонов. */
export function selectLegacyCategory(
    candidates: readonly WorkflowSelection[],
    selected: readonly WorkflowSelection[],
    category: EntityCategory,
    enabled: boolean,
): WorkflowSelection[] {
    const position = (left: WorkflowSelection, right: WorkflowSelection) =>
        left.segmentIndex - right.segmentIndex || left.start - right.start
    const retained = selected.filter(item => item.category !== category).sort(position)

    if (!enabled) {
        return retained
    }

    const available = candidates.filter(item => item.category === category).sort(position)
    let cursor = 0
    const compatible = available.filter(item => {
        while (cursor < retained.length) {
            const previous = retained[cursor]

            if (previous.segmentIndex < item.segmentIndex ||
                (previous.segmentIndex === item.segmentIndex && previous.start + previous.length <= item.start)) {
                cursor++
            } else {
                break
            }
        }

        return cursor === retained.length || !intersects(item, retained[cursor])
    })

    const additions = defaultSelections(compatible).slice(0, Math.max(0, selectionLimit - retained.length))
    return [...retained, ...additions].sort(position)
}
