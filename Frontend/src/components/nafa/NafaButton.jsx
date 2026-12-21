import { NAFA_AVATAR } from './NafaChat';

/** Top-bar launcher, placed next to the bell. */
export default function NafaButton({ open, onClick }) {
  return (
    <button type="button" className={`nafa-launch${open ? ' is-open' : ''}`} onClick={onClick} aria-expanded={open} aria-label="Chat with NAFA, the NFA assistant" title="Ask NAFA">
      <img src={NAFA_AVATAR} alt="" />
      <span>NAFA</span>
      <i className="nafa-launch-dot" aria-hidden="true" />
    </button>
  );
}
