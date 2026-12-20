import { useState, useEffect } from 'react';
import * as signalR from '@microsoft/signalr';

export const useSignalR = (url) => {
  const [isOnline, setIsOnline] = useState(false);
  const [latestAnalysis, setLatestAnalysis] = useState(null);

  useEffect(() => {
    let isMounted = true;
    let retryTimeoutId = null;

    const connection = new signalR.HubConnectionBuilder()
      .withUrl(url)
      .withAutomaticReconnect([1000, 2000, 4000, 8000, 15000, 30000]) // Exponential backoff for dropped connections
      .configureLogging(signalR.LogLevel.Information)
      .build();

    connection.on('ReceiveAnalysis', (result) => {
      if (isMounted) {
        setLatestAnalysis(result);
      }
    });

    connection.onreconnecting(() => {
      if (isMounted) {
        setIsOnline(false);
      }
    });

    connection.onreconnected(() => {
      if (isMounted) {
        setIsOnline(true);
      }
    });

    connection.onclose(() => {
      if (isMounted) {
        setIsOnline(false);
      }
    });

    const startConnection = async () => {
      try {
        await connection.start();
        if (isMounted) {
          setIsOnline(true);
          console.log('Connected to SignalR Hub');
        }
      } catch (e) {
        console.error('Connection failed, retrying in 5s...', e);
        if (isMounted) {
          setIsOnline(false);
          retryTimeoutId = setTimeout(startConnection, 5000);
        }
      }
    };

    startConnection();

    return () => {
      isMounted = false;
      if (retryTimeoutId !== null) {
        clearTimeout(retryTimeoutId);
      }
      connection.stop();
    };
  }, [url]);

  return { isOnline, latestAnalysis };
};
