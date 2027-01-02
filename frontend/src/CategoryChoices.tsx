import { useId } from "react"
import { categoryLabels, type EntityCategory } from "./anonymization-model"
import type { ReviewCategoryChoice } from "./anonymization-category-review"
import type { AnalysisOptions } from "./upload-stream"

const categories = Object.keys(categoryLabels).map(Number) as EntityCategory[]

export function initialAnalysis(): AnalysisOptions {
    return { analyzeCategories: categories, hideCategories: categories }
}

export function AnalysisChoices({ value, disabled, onChange }: {
    value: AnalysisOptions
    disabled: boolean
    onChange: (value: AnalysisOptions) => void
}) {
    const { analyzeCategories, hideCategories } = value

    function toggle(category: EntityCategory, search: boolean, enabled: boolean) {
        const updated = (list: EntityCategory[]) => enabled ? [...list, category] : list.filter(item => item !== category)

        onChange({
            analyzeCategories: search ? updated(analyzeCategories) : analyzeCategories,
            hideCategories: search && enabled ? hideCategories : updated(hideCategories),
        })
    }

    return <>
        <details className="anon-analysis">
            <summary>Настроить анализ</summary>
            <p>Поиск определяет список находок. Скрытие можно изменить после анализа.</p>
            <fieldset disabled={disabled}>
                <div className="anon-analysis-actions">
                    <button type="button" className="anon-text-button" onClick={() => onChange(initialAnalysis())}>Выбрать всё</button>
                    <button type="button" className="anon-text-button" onClick={() => onChange({ analyzeCategories: [], hideCategories: [] })}>Снять всё</button>
                </div>
                <div className="anon-analysis-list">
                    <div className="anon-analysis-row"><span>Категория</span><span>Искать</span><span>Скрыть</span></div>
                    {categories.map(category => {
                        const label = categoryLabels[category]
                        const included = analyzeCategories.includes(category)

                        return <div key={category} className="anon-analysis-row">
                            <span>{label}</span>
                            <label><input type="checkbox" checked={included} aria-label={"Искать — " + label}
                                onChange={event => toggle(category, true, event.target.checked)} /></label>
                            <label><input type="checkbox" checked={hideCategories.includes(category)} disabled={!included}
                                aria-label={"Скрыть — " + label} onChange={event => toggle(category, false, event.target.checked)} /></label>
                        </div>
                    })}
                </div>
            </fieldset>
        </details>
        <p className="anon-analysis-summary">Искать {analyzeCategories.length} из {categories.length} · Скрыть {hideCategories.length}</p>
        {hideCategories.length < categories.length &&
            <p className="anon-inline-notice">Данные без отметки «Скрыть» могут остаться открытыми.</p>}
    </>
}

function count(value: number): string {
    return value.toLocaleString("ru-RU")
}

export default function CategoryChoices({
    choices,
    candidateCount,
    selectedCount,
    pending,
    serverPolicy,
    onMode,
    onToggle,
    onInspect,
}: {
    choices: ReviewCategoryChoice[]
    candidateCount: number
    selectedCount: number
    pending: boolean
    serverPolicy: boolean
    onMode: (mode: "all" | "none") => void
    onToggle: (category: EntityCategory, enabled: boolean) => void
    onInspect: (category: EntityCategory) => void
}) {
    const heading = useId()

    return <section className="anon-category-choices" aria-labelledby={heading}>
        <div className="anon-category-choices-head">
            <div>
                <h4 id={heading}>Что обезличивать</h4>
                <p>Выберите, какие данные заменить маркерами в этом документе. Ничего не отправляется на обезличивание до вашего подтверждения.</p>
            </div>
            <span className="anon-category-total"><b>{count(selectedCount)}</b> из {count(candidateCount)} выбрано</span>
        </div>
        <div className="anon-category-choices-actions">
            <button type="button" className="anon-outline" disabled={pending || !candidateCount} onClick={() => onMode("all")}>Выбрать всё без пересечений</button>
            <button type="button" className="anon-outline" disabled={pending || !candidateCount} onClick={() => onMode("none")}>Снять весь выбор</button>
        </div>
        <p className="anon-category-policy-note">{serverPolicy
            ? "Правило категории применяется ко всему документу. Пересечения ограничивают выбор, а изменение общего правила сбрасывает индивидуальные изменения. Уточнить отдельные находки можно ниже."
            : "Категория выбирает доступные непересекающиеся находки, не меняя другие выбранные категории. Отдельные находки можно уточнить ниже."}</p>
        {choices.length > 0 ? <div className="anon-category-choice-grid">
            {choices.map(choice => <div className="anon-category-choice" key={choice.category} role="group" aria-label={categoryLabels[choice.category]}>
                <div className="anon-category-choice-heading">
                    <strong>{categoryLabels[choice.category]}</strong>
                    <button className="anon-text-button" type="button" onClick={() => onInspect(choice.category)}
                        aria-label={"Показать находки категории " + categoryLabels[choice.category]}>Посмотреть</button>
                </div>
                <span className="anon-category-choice-count">{count(choice.total)} найдено{choice.selected !== undefined && ` · ${count(choice.selected)} выбрано`}</span>
                <div className="anon-category-choice-switch">
                    <button className={"anon-outline " + (choice.enabled === true ? "chosen" : "")} type="button"
                        aria-label={"Скрывать категорию " + categoryLabels[choice.category]} aria-pressed={choice.enabled === true}
                        disabled={pending} onClick={() => onToggle(choice.category, true)}>Скрывать</button>
                    <button className={"anon-outline " + (choice.enabled === false ? "chosen" : "")} type="button"
                        aria-label={"Не скрывать категорию " + categoryLabels[choice.category]} aria-pressed={choice.enabled === false}
                        disabled={pending} onClick={() => onToggle(choice.category, false)}>Оставить</button>
                </div>
            </div>)}
        </div> : <p className="anon-category-policy-note">{candidateCount
            ? "Разбивка по категориям недоступна. Вы по-прежнему можете изменить общий выбор и проверить отдельные находки ниже."
            : "Автоматических находок нет. При необходимости выделите чувствительные данные вручную в исходном документе."}</p>}
    </section>
}
