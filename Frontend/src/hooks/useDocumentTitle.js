import { useEffect } from 'react';
import { appConfig } from '../config/appConfig';

export const useDocumentTitle = (title) => {
  useEffect(() => { document.title = title ? `${title} - ${appConfig.appTitle}` : appConfig.appTitle; }, [title]);
};
