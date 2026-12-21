import { sanitizeHtml } from '../../utils/sanitizeHtml';

export default function SafeHtml({ html, className = '', as: Tag = 'div' }) {
  return <Tag className={className} dangerouslySetInnerHTML={{ __html: sanitizeHtml(html) }} />;
}
