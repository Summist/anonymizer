import test from "node:test"
import assert from "node:assert/strict"
import { batchCategoryChoices, legacyCategoryChoices, selectLegacyCategory } from "../src/anonymization-category-review.ts"

const finding = (category, start, length, segmentIndex = 0) => ({ category, start, length, segmentIndex })
const review = { revision: 1, version: 5, candidateCount: 18, selectedCount: 5, segmentCount: 2, mode: "all" }

test("batch chooser uses all actual detected categories and distinguishes policy from exact selections", () => {
    const choices = batchCategoryChoices({ ...review, categoryCounts: { 1: 0, 2: 10, 21: 8 }, categorySelections: { 2: true, 21: false }, categorySelectedCounts: { 1: 0, 2: 5, 21: 0 } })
    assert.deepEqual(choices, [{ category: 2, total: 10, selected: 5, enabled: true }, { category: 21, total: 8, selected: 0, enabled: false }])
    assert.deepEqual(batchCategoryChoices({ ...review, categoryCounts: { 21: 8 }, mode: "none" }), [{ category: 21, total: 8, selected: undefined, enabled: false }])
    assert.deepEqual(batchCategoryChoices(review), [])
})

test("legacy category choice shows partial state and preserves choices from other categories", () => {
    const retained = finding(7, 0, 8)
    const colliding = finding(2, 4, 8)
    const available = finding(2, 15, 2)
    const overlapping = finding(2, 16, 5)
    const otherSegment = finding(2, 0, 5, 1)
    const candidates = [retained, colliding, available, overlapping, otherSegment]
    const selected = selectLegacyCategory(candidates, [retained], 2, true)
    assert.deepEqual(selected, [retained, available, otherSegment])
    assert.deepEqual(legacyCategoryChoices(candidates, selected), [
        { category: 2, total: 4, selected: 2, enabled: null },
        { category: 7, total: 1, selected: 1, enabled: true },
    ])
    assert.deepEqual(selectLegacyCategory(candidates, selected, 2, false), [retained])
    assert.deepEqual(legacyCategoryChoices(candidates, [retained]).find(choice => choice.category === 2), { category: 2, total: 4, selected: 0, enabled: false })
})
