# Localization glossary (en / ko / zh / ja / ru / de)

Companion to [LOCALIZATION_TASK_PROMPT.md](LOCALIZATION_TASK_PROMPT.md).

## Status of the columns

- **en**: source.
- **ko**: the mod's existing Korean wins where it already uses a term. The game has no official Korean.
- **zh, ru, de**: the game has official translations (`zhCN`, `ruRU`, `deDE`). **Every entry here is unverified** until
  checked against the game's `Wrath_Data/StreamingAssets/Localization/<locale>.json`. Record the check in the
  *verified* column (file name), and correct the entry if the game says otherwise.
- **ja**: the game has no official Japanese. Use standard Japanese Pathfinder 1e terms (Japanese PF RPG rulebooks).
  Katakana for class names, as below.

Only add terms the panel actually shows. A term used in only one description need not be listed.

## 1. Core rules terms

| en | ko | zh | ja | ru | de | verified |
|---|---|---|---|---|---|---|
| Attack of Opportunity | 기회 공격 | 借机攻击 | 機会攻撃 | Атака по возможности | Gelegenheitsangriff | |
| Spell Resistance | 주문 저항 | 法术抗力 | 呪文抵抗 | Устойчивость к магии | Zauberresistenz | |
| Turn-based (mode) | 턴제 | 回合制 | ターン制 | Пошаговый режим | Rundenbasierter Modus | |
| Real time with pause | 실시간 | 即时制 | リアルタイム | Реальное время | Echtzeit | |
| Saving throw | 내성 굴림 | 豁免检定 | セーヴィング・スロー | Спасбросок | Rettungswurf | |
| Fortitude / Reflex / Will | 인내 / 반사 / 의지 | 强韧 / 反射 / 意志 | 頑健 / 反応 / 意志 | Стойкость / Реакция / Воля | Zähigkeit / Reflex / Wille | |
| Area of effect | 효과 범위 | 效果区域 | 効果範囲 | Область действия | Wirkungsbereich | |
| Caster level | 시전자 레벨 | 施法者等级 | 術者レベル | Уровень заклинателя | Zauberstufe | |
| Difficulty Class (DC) | 난이도 (DC) | 难度等级 (DC) | 難易度 (DC) | Сложность (СЛ) | Schwierigkeitsgrad (SG) | |
| Armor Class (AC) | 방어도 (AC) | 防御等级 (AC) | アーマー・クラス (AC) | Класс брони (КБ) | Rüstungsklasse (RK) | |
| Hit points (HP) | 체력 (HP) | 生命值 (HP) | ヒット・ポイント (HP) | Очки здоровья (ОЗ) | Trefferpunkte (TP) | |
| Standard / Move / Swift / Free / Full-round action | 표준 / 이동 / 신속 / 자유 / 전라운드 행동 | 标准 / 移动 / 迅捷 / 自由 / 整轮动作 | 標準 / 移動 / 即行 / フリー / 全ラウンド・アクション | Стандартное / Движение / Быстрое / Свободное / Полнораундовое действие | Standard- / Bewegungs- / Schnelle / Freie / Volle Aktion | |
| Coup de grace | 최후의 일격 | 致命一击 | とどめの一撃 | Добивание | Gnadenstoß | |
| Sneak attack | 급소 공격 | 偷袭 | 急所攻撃 | Скрытая атака | Hinterhältiger Angriff | |
| Flanking | 협공 | 夹击 | 挟撃 | Окружение | In die Zange nehmen | |
| Concealment | 은폐 | 隐蔽 | 視認困難 | Маскировка | Tarnung | |
| Damage reduction | 피해 감소 | 伤害减免 | ダメージ減少 | Снижение урона | Schadensreduzierung | |
| Concentration | 집중 | 专注 | 精神集中 | Концентрация | Konzentration | |
| Touch attack | 접촉 공격 | 接触攻击 | 接触攻撃 | Атака касанием | Berührungsangriff | |
| 5-foot step | 5피트 걸음 | 5尺快步 | 5フィート・ステップ | Шаг на 5 футов | 5-Fuß-Schritt | |
| Charge | 돌격 | 冲锋 | 突撃 | Натиск | Sturmangriff | |
| Grapple | 붙잡기 | 擒抱 | 組みつき | Захват | Ringkampf | |
| Metamagic | 메타매직 | 超魔 | 呪文修正 | Метамагия | Metamagie | |
| Spell slot | 주문 슬롯 | 法术位 | 呪文スロット | Ячейка заклинания | Zauberplatz | |

Notes on the changes from the first draft:
- *Korean DC* was written `난이度` (mixed Hanja); it is `난이도`.
- *Sneak attack*: the first draft's ko `기습 공격` and ru `Атака исподтишка` were both plausible; check the game (ru) and
  the mod's existing Korean before choosing. Same for *Flanking* (ru) and *Charge* (ru), which had literal renderings.
- *Metamagic* (ja): Japanese PF uses 呪文修正 (修正特技), not メタマジック.
- *Move action* (ru): `Сопутствующее` in the first draft is not the move action; use the game's term.

## 2. Status conditions (used in descriptions and logs shown in the panel)

Look these up in the game's buff names (the condition buffs' `DisplayName`) rather than translating.

| en | ko | zh | ja | ru | de | verified |
|---|---|---|---|---|---|---|
| Prone | 넘어짐 | 倒地 | 伏せ状態 | Сбит с ног | Liegend | |
| Stunned | 충격 | 震慑 | 朦朧状態 | Оглушение | Betäubt | |
| Dazed | 멍함 | 晕眩 | 幻惑状態 | Ошеломление | Benommen | |
| Staggered | 비틀거림 | 恍惚 | よろめき状態 | Пошатывание | Wankend | |
| Paralyzed | 마비 | 麻痹 | 麻痺状態 | Паралич | Gelähmt | |
| Helpless | 무력 | 无助 | 無防備状態 | Беспомощность | Hilflos | |
| Confused | 혼란 | 困惑 | 混乱状態 | Замешательство | Verwirrt | |
| Shaken / Frightened / Panicked | 동요 / 공포 / 공황 | 战栗 / 惊恐 / 恐慌 | 怯え / 恐れ / 恐慌 | Потрясение / Испуг / Паника | Erschüttert / Verängstigt / In Panik | |
| Blinded | 실명 | 目盲 | 盲目状態 | Слепота | Blind | |
| Nauseated / Sickened | 구역질 / 메스꺼움 | 反胃 / 恶心 | 吐き気 / 不調 | Тошнота / Недомогание | Übelkeit / Kränkelnd | |
| Fatigued / Exhausted | 피로 / 탈진 | 疲乏 / 力竭 | 疲労 / 過労 | Утомление / Изнеможение | Erschöpft / Entkräftet | |
| Ability drain / damage | 능력치 흡수 / 피해 | 属性吸取 / 伤害 | 能力値吸収 / ダメージ | Иссушение / урон характеристик | Attributsentzug / -schaden | |
| Negative level | 부정적 레벨 | 负向等级 | 負のレベル | Отрицательный уровень | Negative Stufe | |

The first draft's ko *Stunned* `기절` means "fainted"; check the existing Korean strings before choosing.

## 3. The mod's own terms

These have no game equivalent; keep them consistent within each language. The ko column is the mod's current wording
where it exists (`Settings/ModSettings.cs`); fill the rest from the actual English strings, not from this table.

| en | ko | zh | ja | ru | de |
|---|---|---|---|---|---|
| AI Control (mod name) | AI Control | AI Control | AI Control | AI Control | AI Control |
| Role: Tank / DPS / Support / Balanced / Controller | (use existing `Role_*`) | 坦克 / 输出 / 辅助 / 均衡 / 控场 | タンク / アタッカー / サポート / バランス / コントローラー | Танк / Урон / Поддержка / Универсал / Контроль | Tank / Schaden / Unterstützung / Ausgewogen / Kontrolle |
| Range: Melee / Ranged / Mixed | (existing) | 近战 / 远程 / 混合 | 近接 / 遠隔 / 混合 | Ближний бой / Дальний бой / Смешанный | Nahkampf / Fernkampf / Gemischt |
| Spell policy: Conservative / Progressive / Aggressive | (existing) | 保守 / 渐进 / 激进 | 節約 / 段階的 / 積極的 | Экономно / Постепенно / Агрессивно | Sparsam / Schrittweise / Aggressiv |
| Buff / pre-buff | 버프 / 사전 버프 | 增益 / 战前增益 | バフ / 事前バフ | Бафф / Предварительные баффы | Buff / Vorab-Buffs |
| Summoned creature | 소환수 | 召唤生物 | 召喚クリーチャー | Призванное существо | Beschworene Kreatur |
| Animal companion / pet | 동물 동료 | 动物伙伴 | 動物の相棒 | Спутник-животное | Tiergefährte |
| Consumables: potion / scroll / wand | 소모품: 물약 / 두루마리 / 완드 | 消耗品：药水 / 卷轴 / 魔杖 | 消耗品：ポーション / スクロール / ワンド | Расходники: зелье / свиток / жезл | Verbrauchsgüter: Trank / Schriftrolle / Zauberstab |
| Abilities AI must not use (blocklist) | (existing) | AI禁用能力 | AIに使わせない能力 | Способности, запрещённые ИИ | Für die KI gesperrte Fähigkeiten |
| Friendly fire | 아군 피해 | 误伤友军 | 味方への被害 | Урон по союзникам | Eigenbeschuss |
| Hazard area (a harmful spell area on the ground) | 위험 지역 | 危险区域 | 危険エリア | Опасная зона | Gefahrenbereich |
| Dismiss (a spell area) | 해제 | 解除 | 解除 | Развеять | Aufheben |
| Line of sight | 시야 | 视线 | 視線 | Линия видимости | Sichtlinie |
| Reach | 사거리 | 触及 | 間合い | Досягаемость | Reichweite |
| Debug logging | 디버그 로깅 | 调试日志 | デバッグログ | Журнал отладки | Debug-Protokollierung |

Removed from the first draft: *Area Exit* (`지역 출구` / *Gebietsausgang*) meant a map exit, which the mod never shows;
the mod's "exit" is leaving a hazard area. *Trap* and *Target Priority* are not shown in the panel.

## 4. Class names

Only needed where the panel names a class (e.g. Magus or Magic Deceiver options). Take them from the game's locale
files; for ja use katakana (メイガス, キネティシスト, シフター, エルドリッチ・アーチャー). Do not translate archetype or
feature names by hand: if one is shown, read its in-game name at run time from the blueprint instead.

## 5. Language selector (never translated)

`English` · `한국어` · `简体中文` · `日本語` · `Русский` · `Deutsch`
