import mermaid from '@mermaid-js/mermaid-base';
import { LimitError } from '@mermaid-js/core/limits';
import { flowchart } from '@mermaid-js/diagram-flowchart';
import { sequence } from '@mermaid-js/diagram-sequence';
import { state } from '@mermaid-js/diagram-state';
import { classDiagram } from '@mermaid-js/diagram-class';
import { er } from '@mermaid-js/diagram-er';
import { gitGraph } from '@mermaid-js/diagram-gitgraph';
import { pie } from '@mermaid-js/diagram-pie';
import { mindmap } from '@mermaid-js/diagram-mindmap';
import { gantt } from '@mermaid-js/diagram-gantt';
import { timeline } from '@mermaid-js/diagram-timeline';
import { xychart } from '@mermaid-js/diagram-xychart';

const limits = {
    maxSourceLength: 16384, maxNodes: 96, maxEdges: 160, maxDepth: 8,
    maxLayoutWork: 100000, maxOutputLength: 262144
};

function check(key, count) {
    if (count > limits[key]) throw new LimitError(key, limits[key], count, 'Diagram exceeds budget');
}

// These custom layouts count items, but not parent edges, references or
// categories. Check the parsed model once, without a second source parser.
const git = { ...gitGraph, layout(model, ctx) {
    check('maxEdges', model.commits.reduce((n, c) => n + c.parents.length, 0));
    return gitGraph.layout(model, ctx);
} };
const schedule = { ...gantt, layout(model, ctx) {
    let edges = 0;
    for (const { start, end } of model.tasks) {
        if (start === undefined) edges++;
        for (const field of [start, end]) {
            if (/^(after|until)\s+/.test(field)) edges += field.trim().split(/\s+/).length - 1;
        }
    }
    check('maxEdges', edges);
    // Mermaid budgets calendar walks. Also bound sparse domains without excludes.
    const chart = gantt.layout(model, ctx);
    if (chart.domain) check('maxLayoutWork', Math.abs(chart.domain.end - chart.domain.start) / 86400000);
    return chart;
} };
const xy = { ...xychart, layout(model, ctx) {
    if (model.xAxis.categories) check('maxNodes', model.xAxis.categories.length);
    return xychart.layout(model, ctx);
} };

// Both the neutral theme and mindmap's tree layout are bundled in the IIFE.
// JavaScriptCore drains the registration microtasks before our next call.
mermaid.registerPlugins([flowchart, sequence, state, classDiagram, er, git, pie, mindmap, schedule, timeline, xy]);
mermaid.initialize({
    securityLevel: 'stricter', startOnLoad: false, deterministic: true,
    theme: 'neutral', htmlLabels: false, linkSchemes: [], limits,
    output: { cssVariables: false, dataAst: false },
    flowchart: { htmlLabels: false, wrappingWidth: 240, minNodeWidth: 42, rankSpacing: 40, nodeSpacing: 40 },
    sequence: { width: 80, height: 50, actorMargin: 64, diagramMarginX: 10, mirrorActors: true },
    gantt: { useWidth: 760, fontSize: 14, sectionFontSize: 14, barHeight: 26, barGap: 6, leftPadding: 90 }
});
mermaid.preload({ themes: ['neutral'], layouts: ['tree'] });

globalThis.renderDiagram = source => {
    if (source.length > limits.maxSourceLength) return 'limit';
    // No front matter, init directives, styles, actions or resource-bearing
    // shapes. Allow line breaks but never pass HTML through to a browser.
    if (/%%\s*\{|^\s*---|@\s*\{|::\s*icon\s*\(|(?:^|;)\s*(?:click|link|links|style|classDef|linkStyle|callback|cssClass)\b/im.test(source)
        || /<(?:script|img|image|iframe|object|svg|a|style|foreignObject)\b|(?:https?|file|javascript|data):\/\/|javascript:|data:image\/|url\s*\(/i.test(source))
        return 'unsafe';
    const header = source.replace(/^\s*%%[^\n]*/gm, '').trimStart();
    if (!/^(?:flowchart|graph|sequenceDiagram|stateDiagram(?:-v2)?|classDiagram(?:-v2)?|erDiagram|gitGraph|pie|mindmap|gantt|timeline|xychart(?:-beta)?)\b/i.test(header))
        return 'unsupported';
    if (/^gantt\b/i.test(header) && /^[ \t]*todayMarker\b(?![ \t]+off[ \t]*$)/im.test(source)) return 'unsafe';
    try {
        return mermaid.renderSync(source).svg;
    } catch (error) {
        if (error.code === 'LIMIT' || error instanceof RangeError) return 'limit';
        return error.code === 'NOT_LOADED' ? 'unsafe' : 'syntax';
    }
};
