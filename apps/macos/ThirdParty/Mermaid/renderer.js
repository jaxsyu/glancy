import mermaid from '@mermaid-js/mermaid-base';
import { flowchart } from '@mermaid-js/diagram-flowchart';
import { sequence } from '@mermaid-js/diagram-sequence';

// Everything, including the lazy neutral theme, is in the same IIFE.
// JavaScriptCore drains the registration microtasks before our next call.
mermaid.registerPlugins([flowchart, sequence]);
mermaid.initialize({
    securityLevel: 'stricter', startOnLoad: false, deterministic: true,
    theme: 'neutral', htmlLabels: false, linkSchemes: [],
    output: { cssVariables: false, dataAst: false },
    flowchart: { htmlLabels: false, wrappingWidth: 240, minNodeWidth: 42, rankSpacing: 40, nodeSpacing: 40 },
    sequence: { width: 80, height: 50, actorMargin: 64, diagramMarginX: 10, mirrorActors: true },
    limits: {
        maxSourceLength: 16384, maxNodes: 96, maxEdges: 160, maxDepth: 8,
        maxLayoutWork: 100000, maxOutputLength: 262144
    }
});
mermaid.preload({ themes: ['neutral'] });

globalThis.renderDiagram = source => {
    if (source.length > 16384) return 'limit';
    // No front matter, init directives, styles, actions or resource-bearing
    // shapes. Allow line breaks but never pass HTML through to a browser.
    if (/%%\s*\{|^\s*---|@\s*\{|(?:^|;)\s*(?:click|link|links|style|classDef|linkStyle|callback)\b/im.test(source)
        || /<(?:script|img|iframe|object|svg|a|style)\b|(?:https?|file|javascript|data):\/\/|url\s*\(/i.test(source))
        return 'unsafe';
    const header = source.replace(/^\s*%%[^\n]*/gm, '').trimStart();
    if (!/^(?:flowchart|graph|sequenceDiagram)\b/i.test(header)) return 'unsupported';
    try {
        return mermaid.renderSync(source).svg;
    } catch (error) {
        if (error.code === 'LIMIT' || error instanceof RangeError) return 'limit';
        return error.code === 'NOT_LOADED' ? 'unsafe' : 'syntax';
    }
};
