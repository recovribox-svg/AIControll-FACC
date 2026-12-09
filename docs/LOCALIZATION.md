# Localization

The settings panel is available in English, Korean and the seven other languages the game ships: Russian, German,
French, Simplified Chinese, Spanish, Brazilian Portuguese and Italian, plus Japanese (9 December 2026, author request; Claude did the
work in place of the earlier Sonnet task prompt, which this page replaces).

## How it works

- `Settings/ModSettings.cs`: `Language` is saved in `settings.json` as a number. English 0 and Korean 1 keep their
  numbers; the new languages are appended (2-9, Japanese 9). An unknown number (a newer file) falls back to English.
- English and Korean stay in the `Localization.Strings` table. Each other language is one file,
  `Settings/Lang/Strings.<Language>.cs`, keyed like the table. A missing key falls back to English.
- `Localization.HasAllLanguages` (used by the `V070-ROLES`, `V070-MAGIC-FUSION` and `AUDIT-V050` audit checks) now
  also fails on a key missing from any language, an unknown key, or a `{0}`/`{1}`/`{2}` placeholder added or lost.
- The language buttons show each language in its own script, five per row.
- First install only: the panel takes the game's language (`LocalizationManager.CurrentLocale`) the first time it is
  drawn. A saved choice is never changed.
- Logs stay English (they are read for reviews).
- The mod's name stays English in every language, as in Korean.

## Game terms

Every game term in the panel is the game's own, read from its `Wrath_Data/StreamingAssets/Localization/<locale>.json`
(supplied by the author; not committed). Terms used:

| English | Русский | Deutsch | Français | 简体中文 | Español | Português (BR) | Italiano |
|---|---|---|---|---|---|---|---|
| Rage | Ярость | Kampfrausch | Rage | 狂暴 | Furia | Fúria | Ira |
| Mobility | Подвижность | Beweglichkeit | Mobilité | 灵巧 | Movilidad | Mobilidade | Mobilità |
| Fighting Defensively | Оборонительный бой | Defensiv kämpfen | Combattre sur la défensive | 防御式攻击 | Luchar a la defensiva | Combate Defensivo | Combattere sulla Difensiva |
| Power Attack | Сокрушительный удар | Heftiger Angriff | Attaque en puissance | 猛力攻击 | Ataque poderoso | Ataque Poderoso | Attacco Poderoso |
| Combat Expertise | Защитная стойка | Defensive Kampfweise | Expertise du combat | 寓守于攻 | Pericia en combate | Especialização em Combate | Maestria in Combattimento |
| Bardic Performance | Выступление барда | Bardenauftritt | Représentation bardique | 吟游演艺 | Interpretación de bardo | Apresentação Bárdica | Esibizione Bardica |
| Spirit | Дух | Totem | Esprit | 精魂 | Espíritu | Espírito | Spirito |
| Grease | Масло | Schmieren | Graisse | 油腻术 | Grasa | Área Escorregadia | Unto |
| Web | Паутина | Spinnennetz | Toile d'araignée | 蛛网术 | Telaraña | Teia | Ragnatela |
| Cloudkill | Смертельное облако | Todeswolke | Brume mortelle | 死云 | Nube aniquiladora | Névoa Mortal | Nube Mortale |
| Acid Fog | Кислотный туман | Säurenebel | Brume acide | 酸雾术 | Bruma ácida | Névoa Ácida | Nebbia Acida |
| Create Pit | Создать яму | Grube erschaffen | Création de fosse | 次元陷坑 | Crear foso | Criar Fosso | Creare Fossa |
| Dismiss Infusion | Прервать вливание | Infusion aufheben | Dissipation d'injection | 消解注能 | Finalizar infusión | Infusão Dispensada | Interrompere Infusione |
| Magic Fusion | Слияние магии | Magische Fusion | Fusion magique | 魔法融合 | Fusión mágica | Fusão Mágica | Fusione Magica |
| Raise Dead | Возвращение к жизни | Tote erwecken | Rappel à la vie | 复活亡者 | Revivir a los muertos | Reviver os Mortos | Rianimare Morti |
| Resurrection | Воскрешение | Auferstehung | Résurrection | 复生术 | Resurrección | Ressurreição | Resurrezione |
| Dazzling Display | Демонстрация силы | Bedrohliche Darbietung | Démonstration | 炫目武技 | Exhibición deslumbrante | Demonstração Deslumbrante | Maestria Intimorente |
| Dreadful Carnage | Ужасающая резня | Schreckliches Gemetzel | Carnage effroyable | 惧栗屠杀 | Masacre pavorosa | Massacre Terrível | Massacro Terrificante |
| Cantrips | Фокусы | Zaubertricks | Tours de magie | 戏法 | Trucos | Truques | Trucchetti |
| Kineticist | Кинетик | Kinetiker | Cinétiste | 操念使 | Cinético | Cineticista | Cineta |
| Animal Companion | Верный зверь | Tiergefährte | Compagnon animal | 动物伙伴 | Compañero animal | Companheiro Animal | Compagno Animale |
| Spellbook | Книга заклинаний | Zauberbuch | Grimoire | 法术书 | Libro de conjuros | Grimório | Libro degli Incantesimi |
| Alchemist's Fire | Алхимический огонь | Alchemistenfeuer | Feu grégeois | 炽火胶 | Fuego de alquimista | Fogo Alquímico | Fuoco dell'Alchimista |
| Swarm | Рой | Schwarm | Nuée | 集群 | Plaga | Enxame | Sciame |
| Turn-based mode | Походовый режим | Rundenbasierter Modus | Mode Tour par tour | 回合制模式 | Modo por turnos | Modo baseado em turnos | Modalità a Turni |

Mod terms (no game equivalent) per language:

| English | Русский | Deutsch | Français | 简体中文 | Español | Português (BR) | Italiano |
|---|---|---|---|---|---|---|---|
| DPS | Урон | Schaden | Dégâts | 输出 | Daño | Dano | Danni |
| Tank | Танк | Tank | Tank | 坦克 | Tanque | Tanque | Tank |
| Support | Поддержка | Unterstützung | Soutien | 支援 | Apoyo | Suporte | Supporto |
| Balanced | Сбалансированный | Ausgewogen | Équilibré | 均衡 | Equilibrado | Equilibrado | Bilanciato |
| Controller | Контроль | Kontrolle | Contrôle | 控制 | Control | Controle | Controllo |
| Conservative (spell use) | Бережливое | Sparsam | Économe | 节约 | Ahorrador | Econômico | Parsimonioso |
| Aggressive (spell use) | Агрессивное | Aggressiv | Agressive | 激进 | Agresivo | Agressivo | Aggressivo |
| Pure Mage | Чистый маг | Reiner Magier | Mage pur | 纯法师 | Mago puro | Mago puro | Mago puro |
| toggle | переключатель | Schalter | capacité activable | 开关 | aptitud activable | habilidade ativável | abilità attivabile |
| friendly fire | дружественный огонь | Eigenbeschuss | tir allié | 友军误伤 | fuego amigo | fogo amigo | fuoco amico |

"Dismiss Area Effect" has no entry in the game's files; it is described ("area dismissal") rather than named.

## Japanese

The game has no official Japanese. The Japanese table follows the fan translation *WotR Japanese Localization* 1.0.2
(made with Owlcat's permission; rulebook terms from the Japanese PRDJ), read from its `jaJP.json`. Terms used:

| English | 日本語 |
|---|---|
| Rage / Mobility / Fighting Defensively | 激怒 / 機動力 / 防御的戦闘 |
| Power Attack / Bardic Performance / (shaman) Spirit | 強打 / 呪芸 / 霊 |
| Grease / Web / Cloudkill / Acid Fog / Create Pit | グリース / ウェブ / クラウドキル / アシッド・フォッグ / クリエイト・ピット |
| Dismiss Infusion / Magic Fusion | 注入の解除 / 魔法融合 |
| Raise Dead / Resurrection | レイズ・デッド / リザレクション |
| Dazzling Display / Dreadful Carnage | 威圧演武 / 恐るべき虐殺 |
| Cantrips / Kineticist / Animal Companion / Spellbook | 初級秘術呪文 / キネティシスト / 動物の相棒 / 呪文書 |
| Scroll / Wand / Potion / Alchemist's Fire / Swarm | 巻物 / ワンド / ポーション / 錬金術師の火 / スウォーム |
| Turn-based / Melee / Ranged / Support | ターン制 / 近接 / 遠隔 / 支援 |

With that mod active the game's locale is its added number 9, which the panel recognises on a first install.

## Limits

- Not proofread by native speakers. Corrections are welcome as edits to `Settings/Lang/Strings.<Language>.cs`.
- Ability names in the blocklist come from the game at run time, so they are already in the game's language.
