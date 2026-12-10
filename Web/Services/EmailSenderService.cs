using System;
using System.Collections.Generic;

namespace QueryTree.Services
{
	public sealed class EmailSenderService : IEmailSenderService
	{
		private const int TimeoutInSeconds = 60;
		private readonly object _locker = new object();
		private readonly Dictionary<int, DateTime> _messageDeliveryTime = new Dictionary<int, DateTime>();

		public bool TrySetDelivered(int messageId)
		{
			lock (_locker)
			{
				if (!_messageDeliveryTime.TryGetValue(messageId, out var deliveredTime)
					|| deliveredTime.AddSeconds(TimeoutInSeconds) <= DateTime.UtcNow)
				{
					_messageDeliveryTime[messageId] = DateTime.UtcNow;
					return true;
				}
			}

			return false;
		}

		public void ClearDelivered(int messageId)
		{
			lock (_locker)
			{
				_messageDeliveryTime.Remove(messageId);
			}
		}
	}
}
