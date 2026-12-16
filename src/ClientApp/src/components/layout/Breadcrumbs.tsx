import {Fragment} from 'react';
import styled from 'styled-components';
import {Link} from 'react-router-dom';

const Trail = styled.nav`
  margin-bottom: 1rem;
  padding-bottom: .75rem;
  border-bottom: 1px solid ${p => p.theme.colors.gray[300]};
  color: ${p => p.theme.colors.gray[500]};
  font-size: .875rem;

  ol {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: .375rem .625rem;
    list-style: none;
    margin: 0;
    padding: 0;
  }

  li {
    min-width: 0;
    overflow-wrap: anywhere;
  }

  a:hover {
    color: ${p => p.theme.colors.primary};
    text-decoration: underline;
  }

  [aria-current='page'] {
    color: ${p => p.theme.colors.gray[800]};
    font-weight: 600;
  }
`;

export function Breadcrumbs({items}: {items: {label: string; to?: string}[]}) {
  return (
    <Trail aria-label="Шлях до сторінки">
      <ol>
        {items.map(({label, to}, index) => (
          <Fragment key={index}>
            {index > 0 && <li aria-hidden="true">›</li>}
            <li aria-current={index === items.length - 1 ? 'page' : undefined}>
              {to ? <Link to={to}>{label}</Link> : label}
            </li>
          </Fragment>
        ))}
      </ol>
    </Trail>
  );
}
