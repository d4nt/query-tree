namespace QueryTree.Services 
{
	public interface IEmailSenderService 
	{
		bool TrySetDelivered(int messageId);

		/// <summary>Forget a delivery mark, so a failed send can be retried at once.</summary>
		void ClearDelivered(int messageId);
	}
}