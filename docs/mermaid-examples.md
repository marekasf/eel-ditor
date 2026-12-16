# Mermaid diagrams in Eel-ditor

Every type of Mermaid diagram that Eel-ditor draws, with an example of each. Open the preview (Ctrl+Shift+V) to see them; the HTML and PDF export draws them the same way.

Eel-ditor draws the diagrams itself, without Mermaid's script: what it does not understand is listed under the diagram with its line number, and the rest is still drawn. ZenUML (`zenuml`) needs a plugin of Mermaid's and is shown as code.

## Contents

1. [Flowchart](#flowchart)
2. [Swimlanes](#swimlanes)
3. [Agent flow](#agent-flow)
4. [Sequence diagram](#sequence-diagram)
5. [Class diagram](#class-diagram)
6. [State diagram](#state-diagram)
7. [Entity relationship diagram](#entity-relationship-diagram)
8. [User journey](#user-journey)
9. [Gantt chart](#gantt-chart)
10. [Pie chart](#pie-chart)
11. [Quadrant chart](#quadrant-chart)
12. [Requirement diagram](#requirement-diagram)
13. [Use case diagram](#use-case-diagram)
14. [Git graph](#git-graph)
15. [C4 diagram](#c4-diagram)
16. [Mind map](#mind-map)
17. [Timeline](#timeline)
18. [Sankey diagram](#sankey-diagram)
19. [XY chart](#xy-chart)
20. [Block diagram](#block-diagram)
21. [Packet diagram](#packet-diagram)
22. [Kanban board](#kanban-board)
23. [Architecture diagram](#architecture-diagram)
24. [Radar chart](#radar-chart)
25. [Treemap](#treemap)
26. [Venn diagram](#venn-diagram)
27. [Ishikawa (fishbone) diagram](#ishikawa-fishbone-diagram)
28. [Wardley map](#wardley-map)
29. [Cynefin diagram](#cynefin-diagram)
30. [Tree view](#tree-view)
31. [Event modeling](#event-modeling)

## Flowchart

`flowchart` or `graph`, with a direction (`TD`, `LR`, `BT`, `RL`). Node shapes, links (arrows, dotted, thick, circle and cross ends, labels), chains with `&`, subgraphs, `classDef`/`class`/`style`, and `@{ shape: … }`.

```mermaid
---
title: Order flow
---
flowchart LR
    A[Start] --> B{Is it ok?}
    B -->|Yes| C[(Database)]
    B -- No --> D([Stadium]) -.-> E((Circle))
    C ==> F[[Subroutine]] --o G>Flag]
    E --x H{{Hexagon}} & I[/Lean/]
    subgraph one [First group]
      J[\Trap/] --> K(Rounded)
    end
    I --> J
    classDef hot fill:#fdd,stroke:#c00
    class K hot
```

```mermaid
graph TD
    a --> b & c --> d
    subgraph s1
      b
      subgraph s2 [inner]
        c
      end
    end
    d --> a
    e@{ shape: doc, label: "A document" } --> d
```

## Swimlanes

`swimlane-beta`: a flowchart whose top-level subgraphs are lanes.

```mermaid
swimlane-beta LR
    subgraph sales [Sales team]
        lead[Qualify lead]
        quote[Prepare quote]
    end
    subgraph finance [Finance team]
        review{Review terms}
        invoice([Send invoice])
    end
    lead --> quote --> review
    review -->|accepted| invoice
    review -.->|rejected| quote
```

## Agent flow

`agentflow`: a flowchart of agent steps, with `flow … end` containers and the shapes task, tool, input, decision, refdoc and action.

```mermaid
agentflow LR
    brief["Brief"]@{ shape: input }
    flow research [Research]
        search["Search the web"]@{ shape: tool }
        notes["Take notes"]@{ shape: task }
    end
    draft["Draft copy"]@{ shape: task }
    check{"Good enough?"}
    publish["Publish"]@{ shape: action }
    brief --> search --> notes --> draft --> check
    check -->|yes| publish
    check --x|no| draft
```

## Sequence diagram

Participants and actors, messages with every arrow, activations, notes, `autonumber`, `box`, `create`/`destroy`, and the blocks `loop`, `alt`, `opt`, `par`, `critical`, `break` and `rect`.

```mermaid
sequenceDiagram
    autonumber
    actor U as User
    participant B as Browser
    box Server side
    participant S as Server
    participant D@{ "type": "database" } as DB
    end
    U->>B: Open the page
    B->>+S: GET /orders
    S->>D: SELECT * FROM orders
    D-->>S: rows
    Note right of D: Cached for<br>five minutes
    alt has orders
        S-->>B: 200 OK
    else no orders
        S--xB: 404
    end
    loop Every minute
        B-)S: ping
    end
    S->>S: Clean up
    S-->>-B: done
    create participant L as Logger
    S->>L: start
    destroy L
    S-xL: stop
    Note over U,B: The user sees the list
```

## Class diagram

Classes with members, generics, annotations, relations with cardinalities, notes, namespaces.

```mermaid
classDiagram
    direction TB
    class Animal {
        <<abstract>>
        +String name
        +int age
        +makeSound()* void
        +isMammal() bool
    }
    class Duck {
        +String beakColor
        +swim()
        +quack()
    }
    class Fish~T~ {
        -int sizeInFeet
        -canEat() bool
    }
    class Zoo
    Animal <|-- Duck
    Animal <|-- Fish~T~
    Zoo "1" *-- "many" Animal : contains
    Zoo ..> Keeper : employs
    Keeper : +String name
    Keeper : +feed(Animal a)$
    note for Duck "can fly<br>can swim"
```

## State diagram

States, start and end, composite states, choice, fork and join, notes.

```mermaid
stateDiagram-v2
    [*] --> Still
    Still --> [*]
    Still --> Moving : push
    Moving --> Still : stop
    Moving --> Crash
    Crash --> [*]
    state Moving {
        [*] --> Slow
        Slow --> Fast : speed up
        Fast --> Slow
    }
    state check <<choice>>
    Crash --> check
    check --> Still : repaired
    state fork_state <<fork>>
    Still --> fork_state
    fork_state --> A
    fork_state --> B
    note right of Crash : Call<br>the insurer
```

## Entity relationship diagram

Entities with attributes and keys, relationships with crow's-foot cardinalities.

```mermaid
erDiagram
    CUSTOMER ||--o{ ORDER : places
    ORDER ||--|{ LINE-ITEM : contains
    CUSTOMER }|..|{ DELIVERY-ADDRESS : uses
    PRODUCT ||--o{ LINE-ITEM : "ordered in"
    CUSTOMER {
        string name
        string custNumber PK
        string email UK "for the newsletter"
    }
    ORDER {
        int orderNumber PK
        string customer FK
        date placed
    }
```

## User journey

Sections and tasks with a score from 1 to 5 and the people taking part.

```mermaid
journey
    title My working day
    section Go to work
      Make tea: 5: Me
      Go upstairs: 3: Me
      Do work: 1: Me, Cat
    section Go home
      Go downstairs: 5: Me
      Sit down: 5: Me
```

## Gantt chart

Tasks with dates or durations, dependencies (`after`), excluded days, milestones, today's line.

```mermaid
gantt
    title Release 1.2
    dateFormat YYYY-MM-DD
    axisFormat %d %b
    excludes weekends
    section Design
        Requirements      :done,    req, 2026-01-05, 4d
        Mock-ups          :active,  ui,  after req, 5d
    section Build
        Parser            :crit,    p,   after req, 8d
        Preview           :         pv,  after p ui, 6d
        Code freeze       :milestone, after pv, 0d
    section Release
        Release notes     :         rn,  after pv, 2d
        Ship              :crit, milestone, after rn, 0d
```

## Pie chart

```mermaid
pie showData
    title Pets adopted by volunteers
    "Dogs" : 386
    "Cats" : 85.5
    "Rats" : 15
```

## Quadrant chart

```mermaid
quadrantChart
    title Reach and engagement of campaigns
    x-axis Low Reach --> High Reach
    y-axis Low Engagement --> High Engagement
    quadrant-1 We should expand
    quadrant-2 Need to promote
    quadrant-3 Re-evaluate
    quadrant-4 May be improved
    Campaign A: [0.3, 0.6]
    Campaign B: [0.45, 0.23]
    Campaign C: [0.57, 0.69] radius: 10, color: #ff3300
    Campaign D: [0.78, 0.34]
```

## Requirement diagram

```mermaid
requirementDiagram
    requirement test_req {
    id: 1
    text: the test text.
    risk: high
    verifymethod: test
    }
    functionalRequirement test_req2 {
    id: 1.1
    text: the second test text.
    risk: low
    verifymethod: inspection
    }
    element test_entity {
    type: simulation
    }
    test_entity - satisfies -> test_req2
    test_req - contains -> test_req2
```

## Use case diagram

`usecase-beta`: actors, use cases, system boundaries, include and extend.

```mermaid
usecase-beta
direction LR
actor Customer("Customer")
actor Clerk
systemBoundary shop["Order system"]
  Checkout("Place order")
  Pay("Pay")
  Track[Track parcel]
end
Customer --> Checkout
Customer -- "online" --> Track
Clerk --> Pay
Checkout ..> include Pay
```

## Git graph

Commits, branches, checkouts, merges and cherry-picks. `gitGraph TB:` draws it top to bottom.

```mermaid
gitGraph
    commit
    commit id: "Normal" tag: "v1.0.0"
    branch develop
    checkout develop
    commit id: "Reverse" type: REVERSE
    commit
    checkout main
    commit type: HIGHLIGHT
    branch feature
    commit
    checkout develop
    merge feature
    checkout main
    merge develop tag: "v2.0.0"
    cherry-pick id: "Reverse"
```

## C4 diagram

`C4Context`, `C4Container`, `C4Component`, `C4Dynamic` and `C4Deployment`: people, systems, containers, components, boundaries and relations.

```mermaid
C4Context
    title System Context diagram for Internet Banking System
    Enterprise_Boundary(b0, "BankBoundary0") {
        Person(customerA, "Banking Customer A", "A customer of the bank, with personal bank accounts.")
        System(SystemAA, "Internet Banking System", "Allows customers to view information about their bank accounts, and make payments.")
        System_Boundary(b2, "BankBoundary2") {
            SystemDb_Ext(SystemE, "Mainframe Banking System", "Stores all of the core banking information.")
        }
    }
    System_Ext(SystemC, "E-mail system", "The internal Microsoft Exchange e-mail system.")
    Rel(customerA, SystemAA, "Uses")
    Rel(SystemAA, SystemE, "Uses", "SOAP")
    Rel(SystemAA, SystemC, "Sends e-mails", "SMTP")
    Rel_Back(customerA, SystemC, "Sends e-mails to")
    UpdateLayoutConfig($c4ShapeInRow="3", $c4BoundaryInRow="1")
```

## Mind map

The tree comes from the indentation.

```mermaid
mindmap
  root((mindmap))
    Origins
      Long history
      ::icon(fa fa-book)
      Popularisation
        British popular psychology author Tony Buzan
    Research
      On effectiveness<br/>and features
      On Automatic creation
        Uses
            Creative techniques
            Strategic planning
            Argument mapping
    Tools
      Pen and paper
      Mermaid
```

## Timeline

```mermaid
timeline
    title History of Social Media Platform
    section Early days
      2002 : LinkedIn
      2004 : Facebook : Google
    section Growth
      2005 : YouTube
      2006 : Twitter
           : Tumblr
```

## Sankey diagram

Flows as CSV lines: source, target, value.

```mermaid
sankey
    Agricultural waste,Bio-conversion,124.729
    Bio-conversion,Liquid,0.597
    Bio-conversion,Losses,26.862
    Bio-conversion,Solid,280.322
    Bio-conversion,Gas,81.144
    Biofuel imports,Liquid,35
    Biomass imports,Solid,35
    Coal imports,Coal,11.606
    Coal reserves,Coal,63.965
    Coal,Solid,75.571
    Solid,Thermal generation,400.12
    Gas,Thermal generation,81.144
    Liquid,Transport,35.597
```

## XY chart

Bars and lines; `xychart horizontal` turns the chart.

```mermaid
xychart-beta
    title "Sales Revenue"
    x-axis "Month" [jan, feb, mar, apr, may, jun, jul, aug, sep, oct, nov, dec]
    y-axis "Revenue (in $)" 4000 --> 11000
    bar [5000, 6000, 7500, 8200, 9500, 10500, 11000, 10200, 9200, 8500, 7000, 6000]
    line [5000, 6000, 7500, 8200, 9500, 10500, 11000, 10200, 9200, 8500, 7000, 6000]
```

```mermaid
xychart horizontal
    title "Langs"
    x-axis [C#, Rust, Go]
    bar [30, 20, 10]
```

## Block diagram

Blocks in a grid of `columns`, spans (`f:2`), gaps (`space`), nested blocks, block arrows and links.

```mermaid
block
    columns 3
    a["Frontend"] b(("API")) c[("DB")]
    space:3
    block:group1:3
        columns 2
        d e
    end
    arrow<["Go"]>(right) f:2
    a --> b
    b -- "SQL" --> c
```

## Packet diagram

```mermaid
packet
    title TCP Packet
    0-15: "Source Port"
    16-31: "Destination Port"
    32-63: "Sequence Number"
    64-95: "Acknowledgment Number"
    96-99: "Data Offset"
    100-105: "Reserved"
    +1: "URG"
    +1: "ACK"
    +1: "PSH"
    +1: "RST"
    +1: "SYN"
    +1: "FIN"
    112-127: "Window"
```

## Kanban board

```mermaid
kanban
  todo[Todo]
    id1[Create Documentation]
    id2[Create Blog about the new diagram]@{ ticket: MC-2037, assigned: 'knsv', priority: 'High' }
  doing[In progress]
    id6[Create renderer so that it works in all cases.]
  done[Ready for deploy]
    id8[Design grammar]@{ assigned: 'knsv' }
```

## Architecture diagram

Services placed by the sides their edges leave from: `db:L -- R:server` puts the server left of the database.

```mermaid
architecture-beta
    group api(cloud)[API]
    service db(database)[Database] in api
    service disk1(disk)[Storage] in api
    service disk2(disk)[Storage] in api
    service server(server)[Server] in api
    service gateway(internet)[Gateway]
    db:L -- R:server
    disk1:T -- B:server
    disk2:T -- B:db
    server:T --> B:gateway
```

## Radar chart

```mermaid
radar-beta
    title Skills
    axis m["Math"], s["Science"], e["English"]
    axis h["History"], g["Geography"], a["Art"]
    curve a["Alice"]{85, 90, 80, 70, 75, 90}
    curve b["Bob"]{70, 75, 85, 80, 90, 85}
    max 100
    min 0
```

## Treemap

```mermaid
treemap-beta
"Products"
    "Electronics"
        "Phones": 50
        "Computers": 30
        "Accessories": 20
    "Clothing"
        "Men's": 40
        "Women's": 40
"Services": 35
```

## Venn diagram

```mermaid
venn-beta
    title "Team overlap"
    set Frontend
    set Backend
    set Design
    union Frontend,Backend["APIs"]
    union Frontend,Design["UI"]
```

## Ishikawa (fishbone) diagram

The first line is the problem; the indented lines are its causes.

```mermaid
ishikawa-beta
    Blurry Photo
    Process
        Out of focus
        Too slow shutter
            Low light
    User
        Shaky hands
    Equipment
        Dirty lens
        Old camera
    Environment
        Fog
```

## Wardley map

Coordinates are `[visibility, evolution]`.

```mermaid
wardley-beta
title Tea Shop
anchor Business [0.95, 0.63]
anchor Public [0.95, 0.78]
component Cup of Tea [0.79, 0.61]
component Cup [0.73, 0.78]
component Tea [0.63, 0.81]
component Hot Water [0.52, 0.80]
component Kettle [0.43, 0.35]
component Power [0.1, 0.7]
Business -> Cup of Tea
Public -> Cup of Tea
Cup of Tea -> Cup
Cup of Tea -> Tea
Cup of Tea -> Hot Water
Hot Water -> Kettle
Kettle -> Power
evolve Kettle 0.62
note "Standardising power allows Kettles to evolve faster" [0.30, 0.49]
```

## Cynefin diagram

```mermaid
cynefin-beta
  title Incident Response
  complex
    "Investigate root cause"
  complicated
    "Analyse the logs"
  chaotic
    "Act first"
  clear
    "Restart service"
  clear --> chaotic : "Complacency"
```

## Tree view

```mermaid
treeView-beta
    my-project/
        src/
            index.js ## entry point
            util.js
        package.json
        README.md
```

## Event modeling

```mermaid
eventmodeling
tf 01 ui CartUI
tf 02 cmd AddItem
tf 03 evt ItemAdded
tf 04 rmo CartItems
tf 05 ui CartUI
tf 06 cmd Checkout
tf 07 evt CheckedOut
```
