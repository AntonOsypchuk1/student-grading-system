import {newItem, type DraftItem, type RubricDraft} from './rubricDraft.ts';

// ex08 from exhaust-atomic-v1.json, used in final-gemini-evidence-recovery-v2.
// Titles and the high-priority flag on conflict resolution are demo additions.
type ExampleItem = Pick<DraftItem, 'points' | 'requirement' | 'evidenceRule'> &
  Partial<Pick<DraftItem, 'critical' | 'distinctEvidenceGroup'>>;

const criteria: {title: string; items: ExampleItem[]}[] = [
  {
    title: 'Командна робота',
    items: [
      {
        points: '10',
        requirement: 'Підтверджено командну роботу чотирьох учасників',
        evidenceRule: 'Доказ реальних окремих учасників і командної роботи; симуляція одним студентом не доводить участі чотирьох.',
      },
    ],
  },
  {
    title: 'Спільний репозиторій та гілки',
    items: [
      {
        points: '10',
        requirement: 'Створено спільний репозиторій і README',
        evidenceRule: 'Видимий репозиторій та README з даними учасника або учасників.',
      },
      {
        points: '5',
        requirement: 'Наведено власні HTML-файли для імітованих учасників',
        evidenceRule: 'Показано окремі HTML-файли з вмістом або їх наявність у репозиторії.',
      },
      {
        points: '5',
        requirement: 'Продемонстровано робочі окремі гілки',
        evidenceRule: 'Видимий перелік трьох гілок або їх комітів.',
      },
    ],
  },
  {
    title: 'Об’єднання змін',
    items: [
      {
        points: '10',
        requirement: 'Підтверджено об’єднання змін гілок',
        evidenceRule: 'Власний граф/історія merge або інше пряме підтвердження, не тільки текст.',
      },
      {
        points: '15',
        requirement: 'Спільний index.html містить посилання на окремі HTML-файли',
        evidenceRule: 'Видимий код або сторінка з відповідними посиланнями.',
      },
    ],
  },
  {
    title: 'Розв’язання конфліктів у Git',
    items: [
      {
        points: '10',
        requirement: 'Продемонстровано конфліктні зміни одного рядка',
        evidenceRule: 'Власні зміни title або підтвердження конфлікту між гілками; недостатньо згадки умови.',
      },
      {
        points: '15',
        requirement: 'Продемонстровано вирішення конфлікту через PR або локальне вирішення',
        evidenceRule: 'Видимий результат розв’язання конфлікту, наприклад об’єднаний PR із відповідною зміною; не лише список гілок.',
        distinctEvidenceGroup: 'execution-proof',
        critical: true,
      },
      {
        points: '10',
        requirement: 'Показано фінальний стан main після розв’язання конфліктів',
        evidenceRule: 'Окремий доказ фінального стану або історії з результатом; список гілок не доказ.',
        distinctEvidenceGroup: 'execution-proof',
      },
    ],
  },
  {
    title: 'Публікація результату',
    items: [
      {
        points: '10',
        requirement: 'Підтверджено публікацію результату у віддаленому репозиторії',
        evidenceRule: 'Віддалений репозиторій із файлами та ознаками об’єднаних змін.',
      },
    ],
  },
];

export function createExampleRubric(): RubricDraft {
  return {
    maxScore: '100',
    criteria: criteria.map(criterion => ({
      id: crypto.randomUUID(),
      title: criterion.title,
      items: criterion.items.map(item => ({...newItem(), ...item})),
    })),
  };
}
