import { htmlToText } from '../../utils/plainText';

/** Shows user-entered text as plain text. HTML in older documents is converted to text, never rendered. */
export default function PlainText({ text, className = '', as: Tag = 'div' }) {
  return <Tag className={`nfa-plain-text ${className}`}>{htmlToText(text)}</Tag>;
}
