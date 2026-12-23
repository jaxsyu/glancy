// The result contains only UTF-16 start, length and colour triples. No HTML,
// DOM, plugins or native callbacks. Run Prism's language hooks on the raw tree.
(function () {
    const colors = new Map();
    [
        'keyword atrule important tag deleted directive interpolation-punctuation',
        'function class-name builtin selector property attr-name key title symbol variable',
        'string char regex attr-value value inserted url code-snippet',
        'number constant boolean null entity coord',
        'comment prolog doctype cdata'
    ].forEach((names, index) => names.split(' ').forEach(name => colors.set(name, index + 1)));

    // Prism calls itself for embedded grammars, including interpolation.
    const tokenize = Prism.tokenize;
    let nesting = 0;
    Prism.tokenize = function (code, grammar) {
        if (nesting >= 24) throw Error();
        nesting++;
        try { return tokenize(code, grammar); }
        finally { nesting--; }
    };

    return function (language, code) {
        const env = { language, code, grammar: Prism.languages[language] };
        Prism.hooks.run('before-tokenize', env);
        env.tokens = Prism.tokenize(env.code, env.grammar);
        Prism.hooks.run('after-tokenize', env);

        let start = 0, count = 0;
        const runs = [];
        function visit(node, color, depth) {
            if (typeof node === 'string') {
                // A hook may replace the input with placeholders. Reject the
                // entire tree if any leaf fails to reconstruct the exact source.
                if (!code.startsWith(node, start)) throw Error();
                if (color && node.length) {
                    const last = runs.length - 3;
                    if (last >= 0 && runs[last + 2] === color && runs[last] + runs[last + 1] === start) {
                        runs[last + 1] += node.length;
                    } else {
                        if (runs.length >= 1536 * 3) throw Error();
                        runs.push(start, node.length, color);
                    }
                }
                start += node.length;
            } else if (Array.isArray(node)) {
                for (const child of node) visit(child, color, depth);
            } else {
                if (++count > 4096 || depth >= 24) throw Error();
                let own = colors.get(node.type);
                if (!own && node.alias) {
                    for (const name of [].concat(node.alias)) {
                        own = colors.get(name);
                        if (own) break;
                    }
                }
                visit(node.content, own || (node.type === 'interpolation' ? 0 : color), depth + 1);
            }
        }
        visit(env.tokens, 0, 0);
        if (start !== code.length) throw Error();
        return JSON.stringify(runs);
    };
})();
