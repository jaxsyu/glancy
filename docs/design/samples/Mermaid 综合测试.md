# Mermaid 综合测试

这份阅读样本含十一类离线图表。可切换源码对照，或在独立窗口放大查看。改稿请使用临时副本。

## 8.1 流程图

从「打开 Markdown 文件」走两遍。「否」直接到「保持 Clean」，「是」先标记再保存。

```mermaid
flowchart TD
    A[打开 Markdown 文件] --> B{是否修改内容?}
    B -->|否| C[保持 Clean]
    B -->|是| D[标记 Dirty]
    D --> E[保存文件]
    E --> C
```

## 8.2 时序图

User、Editor 和 File System 之间有六条消息。沿虚线从文件系统读回原始内容。

```mermaid
sequenceDiagram
    participant U as User
    participant E as Editor
    participant F as File System
    U->>E: 打开 Markdown
    E->>F: 读取文件
    F-->>E: 返回原始内容
    E-->>U: 渲染文档
    U->>E: 编辑内容
    E-->>U: 显示 Dirty
```

## 8.3 子图与回路

月亮下方另起一行。未通过时沿虚线回到起点。

```mermaid
graph RL
    subgraph 检查
        A["第一行 🌙<br/>第二行，Hello！"] --> B{检查通过？}
    end
    B -->|是| C[完成]
    B -.->|否| A
```

## 8.4 条件与循环

三次之内打开成功就阅读，失败就重试。留意注释和返回方向。

```mermaid
sequenceDiagram
    participant A as 读者
    participant B as 阅读器
    Note over A,B: 本地阅读
    loop 最多三次
        A->>B: 打开
        alt 成功
            B-->>A: 阅读
        else 失败
            B-->>A: 重试
        end
    end
```

## 9.1 状态图 · 阅读会话

架构设计 §3.1 原图。五个状态、十三条转换。首次失败可重试，刷新失败仍保留旧版。

```mermaid
stateDiagram-v2
    [*] --> Opening
    Opening --> Ready: 首次读取成功
    Opening --> Failed: 无可显示内容
    Failed --> Opening: 重试
    Ready --> Refreshing: 原路径变化
    Refreshing --> Ready: 新版本就绪
    Refreshing --> Stale: 更新失败、取消或原件移走
    Stale --> Refreshing: 再次变化或手动重试
    Ready --> [*]: 关闭
    Stale --> [*]: 关闭
    Opening --> [*]: 取消
    Refreshing --> [*]: 关闭
    Failed --> [*]: 关闭
```

## 9.2 复合状态 · 借阅

查看「阅读服务」内部的起止点、别名、准备过程和右侧说明。

```mermaid
stateDiagram
    state "阅读服务" as Reading {
        [*] --> Busy
        Busy --> Done : 准备完成
        Done --> [*]
    }
    [*] --> Reading
    Reading --> [*]
    note right of Reading : 支持 A & B
```

## 10.1 类图 · 书签

书签有页码和跳转方法。书架可以保存多个书签。

```mermaid
classDiagram
    Shelf "1" --> "*" Bookmark : 保存
    class Bookmark {
        -int page
        +jump() void
    }
```

## 10.2 类图 · 馆藏

对照接口实现和继承，书与书架分别以空心和实心菱形连接图书馆。标签集合使用泛型。

```mermaid
classDiagram-v2
    class Book {
        +String title
        -int pages
        #List~String~ tags
        +read(int page) bool
    }
    class Library
    Library "1" o-- "*" Book : 收藏
    Document <|-- Book
    Library *-- Shelf
    Readable <|.. Document
    Member --> Library : 借阅
```

## 11.1 ER 图 · 读者证

每位读者对应一张借阅证。

```mermaid
erDiagram
    READER ||--|| CARD : 持有
```

## 11.2 ER 图 · 借阅记录

读者可以还没有借阅记录。图书与作者为多对多。检查主键、外键和姓名备注。

```mermaid
erDiagram
    READER ||--o{ LOAN : 借阅
    BOOK ||--|{ LOAN : 对应
    READER ||--|| CARD : 持有
    BOOK }o--o{ AUTHOR : 作者
    READER {
        int id PK
        string name "姓名"
    }
    LOAN {
        int id PK
        int reader_id FK
        int book_id FK
    }
```

## 12.1 Git 分支图 · 修订

在 proof 分支校对，再合回主线。

```mermaid
gitGraph
    commit id: "初稿"
    branch proof
    commit id: "校对"
    checkout main
    merge proof tag: "定稿"
```

## 12.2 Git 分支图 · 版本发布

从测试分支挑选提交，再合并文档和测试分支。方块、叉、樱桃和空心圆标记不同操作。

```mermaid
gitGraph
    commit id: "起点" tag: "v1.0"
    branch test
    commit id: "测试" type: HIGHLIGHT
    checkout main
    commit id: "修复" type: REVERSE
    branch docs
    commit id: "文档"
    checkout main
    cherry-pick id: "测试"
    merge docs tag: "v1.1"
    merge test
```

## 13.1 饼图 · 每日阅读

通勤二十分钟，睡前三十分钟。两个扇区应占 40% 和 60%。

```mermaid
pie title 每日阅读时间
    "通勤" : 20
    "睡前" : 30
```

## 13.2 饼图 · 家庭消费

图例保留小数和完整分类名。住房约占四成，学习约占二十分之一。

```mermaid
pie showData
    title 家庭消费
    "住房" : 3000
    "日用 & 餐饮" : 2100.5
    "交通" : 870
    "家庭旅行与周末短途出行" : 1200
    "学习" : 400
```

## 14.1 思维导图 · 行李

行李分为随身和托运两类。

```mermaid
mindmap
  行李
    随身
    托运
```

## 14.2 思维导图 · 读书计划

沿技术、文学、科学三条分支核对书目。旅行笔记使用两行标题。

```mermaid
mindmap
  root((读书计划))
    技术
      a[Swift 与系统设计]
      b(开源社区)
    文学
      c{{短篇选集}}
      d[旅行笔记<br/>北海道与九州的两种风景]
    科学
      e((宇宙))
```

## 15.1 甘特图 · 行程

3 月 7 日出发，京都两天、大阪三天。两段首尾相接，跨越夏令时切换日。

```mermaid
gantt
    title 春日行程
    dateFormat YYYY-MM-DD
    axisFormat %m-%d
    tickInterval 1day
    todayMarker off
    京都 :k, 2026-03-07, 2d
    大阪 :o, after k, 3d
```

## 15.2 甘特图 · 阅读器排期

1 月 5 日开始。调研、原型、实现依次为 3、4、5 天，17 日验收。测试在 14 日独立开始。

```mermaid
gantt
    title 阅读器排期
    dateFormat YYYY-MM-DD
    axisFormat %m-%d
    todayMarker off
    section 设计
    调研 :done, a, 2026-01-05, 3d
    原型 :active, b, after a, 4d
    section 交付
    实现 :crit, c, after b, 5d
    验收 :milestone, after c, 0d
    测试 :d, 2026-01-14, 5d
```

## 16.1 时间线 · 读书会

周五定书，周日交流。

```mermaid
timeline
    title 本周读书会
    周五 : 选书
    周日 : 交流读后感
```

## 16.2 时间线 · 关西旅行

前两天在京都，后两天在大阪。周一和周三分别有两项活动。

```mermaid
timeline
    title 春日关西之旅
    section 京都
        周一 : 抵达车站 : 夜游鸭川
        周二 : 在清水寺附近的小路散步
    section 大阪
        周三 : 参观大阪城 : 大阪烧
        周四 : 回家
```

## 17.1 XY 柱状图 · 阅读量

一至三月分别读完 2、5、3 本。

```mermaid
xychart
    title "每月读完的书"
    x-axis ["一月", "二月", "三月"]
    y-axis "本" 0 --> 6
    bar [2, 5, 3]
```

## 17.2 XY 折线图 · 气温

早上零下 2.5 度，午后升到 6 度，晚上回到零度。

```mermaid
xychart-beta
    title "春日气温"
    x-axis ["早上", "午后", "晚上"]
    y-axis "摄氏度" -5 --> 10
    line [-2.5, 6, 0]
```

## 17.3 XY 混合图 · 月度分析

两组柱子并排，折线穿过柱子时仍应可辨。三月订单为负，四月订单为 15.5。

```mermaid
xychart-beta
    title "每月净增量"
    x-axis ["一月", "二月", "三月", "四月"]
    y-axis "数量" -10 --> 30
    bar "门店" [5, 14, 12, -3]
    bar "订单" [10, 20, -5, 15.5]
    line "均值" [5, 12, 14, 10]
    line "计划" [0, -2.5, 15, 25]
```
