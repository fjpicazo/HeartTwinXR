
import sys
import os
sys.path.append(os.path.dirname(os.path.abspath(__file__)))

# test_chatbot.py
from userInteraction.heartBuddyBot import prompt_user

print("Heart defect chat bot")
print("Type 'exit' to quit.")

while True:
    user_input = input("You: ")
    if user_input.lower() in ['exit', 'quit']:
        break

    response = prompt_user(user_input)
    print("Bot:", response)