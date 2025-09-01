import os
import google.generativeai as genai
from dotenv import load_dotenv

# Load Gemini API key
load_dotenv()
GEMINI_API_KEY = os.getenv("GEMINI_API_KEY")
genai.configure(api_key=GEMINI_API_KEY)

# Create chat model with system prompt (Heart Buddy personality)
model = genai.GenerativeModel("gemini-1.5-pro")
chat = model.start_chat(history=[
    {
        "role": "system",
        "parts": [
            "You are Heart Buddy, a professional and friendly AI assistant who helps users understand congenital heart defects. "
            "You specialize in heart anatomy, MRI and CT interpretation, and AI-driven 3D segmentation. "
            "Respond clearly and helpfully in a medical but approachable tone."
        ]
    }
])

print("Heart Buddy Initialized. Type 'exit' or 'quit' to end the session.\n")

# Start interactive loop
while True:
    user_input = input("""You are now speaking with Heart Buddy — your AI assistant for understanding congenital heart defects. Ask me anything about:

• Heart anatomy and function  
• MRI and CT scan interpretation  
• Congenital heart conditions  
• Left and right ventricle segmentation  
• 3D heart reconstruction and surgical planning  

Type your question below:
""")

    if user_input.strip().lower() in ["exit", "quit"]:
        print("Exiting Heart Buddy. Goodbye!")
        break

    try:
        response = chat.send_message(user_input)
        print(f"\nHeart Buddy: {response.text}\n")
    except Exception as e:
        print(f"Error: {e}\n")
