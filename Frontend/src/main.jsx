import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import App from './App';
import './styles/theme.css';
import './styles/layout.css';
import './styles/components.css';
import './styles/pages.css';
import './styles/nafa.css';
import './styles/mobile.css';
import { checkForStaleBuild } from './utils/buildCheck';
import { installInputGuard } from './utils/plainText';
import { connectNativeApp } from './utils/nativeApp';

checkForStaleBuild();
installInputGuard();
connectNativeApp();

createRoot(document.getElementById('root')).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
