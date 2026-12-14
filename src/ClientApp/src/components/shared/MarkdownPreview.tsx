import {Fragment, ReactNode} from 'react';
import styled from 'styled-components';

const Preview = styled.div`
  overflow-wrap: anywhere; line-height: 1.6;
  p { white-space: pre-wrap; margin: .5rem 0; }
  ul, ol { padding-left: 1.5rem; list-style-position: outside; }
  ul { list-style-type: disc; } ol { list-style-type: decimal; }
  pre { white-space: pre-wrap; background: ${p => p.theme.colors.gray[100]}; padding: .75rem; border-radius: 4px; }
  h2, h3, h4 { margin: .75rem 0 .25rem; }
`;
function inline(text: string): ReactNode[] {
  return text.split(/(\*\*[^*]+\*\*|`[^`]+`|\*[^*]+\*)/g).map((part, i) =>
    part.startsWith('**') && part.endsWith('**') && part.length > 4 ? <strong key={i}>{part.slice(2,-2)}</strong>
      : part.startsWith('`') && part.endsWith('`') && part.length > 2 ? <code key={i}>{part.slice(1,-1)}</code>
      : part.startsWith('*') && part.endsWith('*') && part.length > 2 ? <em key={i}>{part.slice(1,-1)}</em> : part);
}
// Intentionally limited Markdown subset. React escapes all content; no raw HTML or remote media.
export function MarkdownPreview({text}: {text: string}) {
  const lines = text.replace(/\r\n/g, '\n').split('\n');
  const blocks: ReactNode[] = [];
  for (let i = 0; i < lines.length;) {
    const start = i, line = lines[i++];
    if (line.startsWith('```')) {
      const code: string[] = [];
      while (i < lines.length && !lines[i].startsWith('```')) code.push(lines[i++]);
      if (i < lines.length) i++;
      blocks.push(<pre key={start}><code>{code.join('\n')}</code></pre>); continue;
    }
    const h = /^(#{1,3})\s+(.+)$/.exec(line);
    if (h) { const Tag = h[1].length === 1 ? 'h2' : h[1].length === 2 ? 'h3' : 'h4'; blocks.push(<Tag key={start}>{inline(h[2])}</Tag>); continue; }
    const list = /^(?:[-*]\s+|\d+\.\s+)/.exec(line);
    if (list) {
      const ordered = /^\d/.test(line), pattern = ordered ? /^\d+\.\s+/ : /^[-*]\s+/;
      const items = [line.replace(pattern,'')];
      while (i < lines.length && pattern.test(lines[i])) items.push(lines[i++].replace(pattern,''));
      const Tag = ordered ? 'ol' : 'ul'; blocks.push(<Tag key={start}>{items.map((item, j) => <li key={j}>{inline(item)}</li>)}</Tag>); continue;
    }
    if (line.trim()) blocks.push(<p key={start}>{inline(line)}</p>);
    else blocks.push(<Fragment key={start}/>);
  }
  return <Preview>{blocks}</Preview>;
}
